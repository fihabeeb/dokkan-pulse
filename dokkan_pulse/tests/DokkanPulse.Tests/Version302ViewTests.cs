using System.Windows;
using System.Windows.Threading;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.App.Views;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;
using static DokkanPulse.Core.Conditions.ConditionNode;

namespace DokkanPulse.Tests;

/// <summary>
/// 3.0.2 release check, run inside <see cref="Version34ViewTests"/> (WPF allows one Application per test process): the
/// condition builder (category picker, This mod's tab grouped by owner), the Categories window, the Codes screen's
/// Categories view and the passive table's condition tooltip load in a real window. Binding errors are caught by that
/// test's listener.
/// </summary>
internal static class Version302Screens
{
    /// <summary>Makes a mod + form using a category condition, shows the 3.0.2 screens, and returns the form's passive tooltips.</summary>
    public static (long Mod, List<string?> Tips) Show(AppServices services, GameDbFixture game, FakeDialogs dialogs)
    {
        var db = services.Db!;
        var blocked = db.BlockedModIds();
        var m = Enumerable.Range(0, 5000).Select(i => 223_457L + 37 * i)
            .First(x => !blocked.Contains(x) && db.FindOwner(x) == null && IdAllocator.IsValidFormId(IdAllocator.FirstFormSuggestion(x, null)) &&
                        Enumerable.Range(0, 3).All(k => !blocked.Contains(IdAllocator.FirstFormSuggestion(x, null) + k * IdAllocator.FormStep)));
        db.CreateMod(m, "UI 302", "Base", "");
        db.CreateCards(m, CardRarity.Lr, 13, 823, "UI", "UI");
        var f = db.SuggestFormId(m);
        db.AddForm(m, f, "Form", m, "Form passive", "");
        PassiveInput Guard(Core.Conditions.ConditionNode c) => new() { ExecTimingType = 1, EfficacyType = 78, TargetType = 1, CalcOption = 2, Conditions = c };
        db.AddPassive(m, Guard(Ref(-1)), [new CausalityInput(34, 2, 1, 3)]);
        db.AddPassive(f, Guard(And(Ref(m), Ref(1206))));

        void ShowWindow(Window window, Action<Window>? then = null)
        {
            window.Left = -10000;
            window.Top = -10000;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            try
            {
                window.Show();
                Settle(window);
                then?.Invoke(window);
            }
            finally { window.Close(); }
        }
        Window Host(FrameworkElement view, object vm)
        {
            view.DataContext = vm;
            return new Window { Content = view, Width = 1400, Height = 900 };
        }

        // The builder on the form: category picker (34, then 67 switching), This mod's tab grouped by owner, Built-in search.
        var builder = new ConditionBuilderViewModel(services, f, "", []);
        ShowWindow(new ConditionBuilderWindow { DataContext = builder }, w =>
        {
            builder.NewTypeId = 34;
            builder.NewValue2CategoryId = 1;
            Settle(w);
            builder.NewTypeId = 67;
            builder.NewValue1Text = "2";
            Settle(w);
            builder.SelectedTab = 1;
            Settle(w);
            // The form has no own conditions yet: only the base's group (its condition, used by both).
            if (!builder.ModConditions.Any(c => c.Id == m && c.Group == $"Base {m}"))
                throw new InvalidOperationException("This mod's tab should list the base's condition.");
            builder.SelectedTab = 2;
            builder.BuiltInQuery = "Fusion";
            Settle(w);
        });

        // The Categories window (from the builder) and the Codes screen's read-only view.
        ShowWindow(new CategoryListWindow { DataContext = new CategoryListViewModel(game.Game.CardCategories, builder.UseCategory, _ => { }) }, Settle);
        var codes = new CodesViewModel(services, dialogs, () => { });
        ShowWindow(Host(new CodesView(), codes), w =>
        {
            codes.SelectedList = codes.Lists.Single(l => l.IsCategories);
            Settle(w);
        });

        // The form's passive table: the conditions tooltip names the category.
        var tips = new List<string?>();
        var editor = new ModEditorViewModel(services, dialogs, f, () => { }, _ => { });
        ShowWindow(Host(new ModEditorView(), editor), w =>
        {
            editor.SelectedTab = ModEditorViewModel.PassiveTab;
            Settle(w);
            tips.AddRange(editor.Rows.Select(r => r.ConditionsTip));
        });
        return (m, tips);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    /// <summary>What the tooltip must say.</summary>
    public static void CheckTips(long m, List<string?> tips)
    {
        var tip = Assert.Single(tips);
        Assert.Contains($"{m}&1206", tip);
        Assert.Contains("3+ \"Fusion\" (1) category allies attacking this turn   [base", tip);
        Assert.Contains("1206 – 1+ \"Fusion\" (1) category allies in the deck   [built-in]", tip);
    }
}
