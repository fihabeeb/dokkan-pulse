using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.App.Views;
using DokkanPulse.Core;
using DokkanPulse.Core.Data;

namespace DokkanPulse.Tests;

/// <summary>
/// V3.4 release check: the V3 screens (mod editor on the base and on a form with a transformation, every tab, and
/// New mod with the copy-forms question) load in a real window with no XAML or binding errors. Also runs the 3.0.2
/// screens (<see cref="Version302Screens"/>): WPF allows only one Application per test process.
/// </summary>
/// <summary>Runs alone (no other test in parallel), for the moment the WPF Application exists.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfWindowCollection : ICollectionFixture<GameDbFixture>
{
    public const string Name = "WPF windows (alone)";
}

[Collection(WpfWindowCollection.Name)]
public sealed class Version34ViewTests(GameDbFixture game) : IDisposable
{
    private readonly TempFolder _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private sealed class Errors : TraceListener
    {
        public List<string> Lines { get; } = [];
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { if (message != null) lock (Lines) Lines.Add(message); }
    }

    [Fact]
    public void The_v3_screens_load_without_xaml_or_binding_errors()
    {
        var services = new AppServices(new StartupOptions(PatchDb: TestFiles.CopyOfPatchDb(_tmp), Sandbox: _tmp.Combine("sandbox")), preloadedGame: game.Game);
        var db = services.Db!;
        var blocked = db.BlockedModIds();
        var m = Enumerable.Range(0, 5000).Select(i => 123_457L + 37 * i)
            .First(x => !blocked.Contains(x) && IdAllocator.IsValidFormId(IdAllocator.FirstFormSuggestion(x, null)) &&
                        Enumerable.Range(0, 3).All(k => !blocked.Contains(IdAllocator.FirstFormSuggestion(x, null) + k * IdAllocator.FormStep)));
        var f = IdAllocator.FirstFormSuggestion(m, null);
        db.CreateModFromCopy(m, "", "UI", "", CopySource.Game, 1034031, [f]);

        Exception? failure = null;
        object? previousResources = null, previousWrapper = null;
        (long Mod, List<string?> Tips) v302 = default;
        var errors = new Errors();
        var thread = new Thread(() =>
        {
            try
            {
                // The app's resources (App.xaml) without starting the app. The Application is cleared again afterwards
                // (see Finally); this collection runs alone, so no other test sees it meanwhile.
                Assert.Null(Application.Current);
                var asm = typeof(DokkanPulse.App.App).Assembly;
                // Windows (3.0.2 part) load their icon (/Assets/DokkanPulse.ico) from the resource assembly, which in the
                // test host would be the test runner: point it at the app for this test (put back in Finally).
                previousResources = ResourceAssemblyField.GetValue(null);
                ResourceAssemblyField.SetValue(null, asm);
                // An earlier test may already have cached the lookup for "/…" resources with the test runner's assembly.
                previousWrapper = ResourceWrapperField.GetValue(null);
                ResourceWrapperField.SetValue(null, null);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
#pragma warning disable WPF0001 // ThemeMode: as App.xaml's ThemeMode="System" (Fluent styles such as AccentButtonStyle)
                app.ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
                var name = asm.GetName().Name;
                var res = new ResourceDictionary();
                res.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/{name};component/Themes/Colors.xaml") });
                res.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/{name};component/Themes/Styles.xaml") });
                res["BoolToVisibility"] = new BooleanToVisibilityConverter();
                res["NullToCollapsed"] = new DokkanPulse.App.NullToCollapsedConverter();
                res["EmptyToCollapsed"] = new DokkanPulse.App.EmptyToCollapsedConverter();
                res["InverseBoolToVisibility"] = new DokkanPulse.App.InverseBoolToVisibilityConverter();
                res["UsedToOpacity"] = new DokkanPulse.App.UsedToOpacityConverter();
                res["AllEqual"] = new DokkanPulse.App.AllEqualConverter();
                res["InverseBool"] = new DokkanPulse.App.InverseBoolConverter();
                app.Resources = res;
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Listeners.Add(errors);
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

                var dialogs = new FakeDialogs();
                var probe = new List<string>();
                void Show(FrameworkElement view, object vm, Action<Window>? then = null)
                {
                    view.DataContext = vm;
                    var window = new Window
                    {
                        Content = view, Width = 1400, Height = 900, Left = -10000, Top = -10000,
                        ShowActivated = false, ShowInTaskbar = false,
                    };
                    try
                    {
                        window.Show();
                        Settle(window);
                        then?.Invoke(window);
                    }
                    finally { window.Close(); }
                }

                // Self-check: a broken binding is caught by the listener.
                var bad = new TextBlock();
                bad.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("NoSuchProperty"));
                Show(bad, new object());
                lock (errors.Lines) { probe.AddRange(errors.Lines); errors.Lines.Clear(); }
                if (!probe.Any(l => l.Contains("NoSuchProperty", StringComparison.Ordinal)))
                    throw new InvalidOperationException("The binding-error listener didn't catch the probe.");

                foreach (var id in new[] { m, f })
                {
                    var editor = new ModEditorViewModel(services, dialogs, id, () => { }, _ => { });
                    Show(new ModEditorView(), editor, w =>
                    {
                        for (var tab = 0; tab <= ModEditorViewModel.PassiveTab; tab++)
                        {
                            editor.SelectedTab = tab;
                            Settle(w);
                        }
                    });
                }

                var list = new ModsListViewModel(services, dialogs, _ => { });
                Show(new ModsListView(), list, w =>
                {
                    list.StartNewModCommand.Execute(null);
                    list.NewMod!.IsCopyOfficial = true;
                    list.NewMod.SourceCardId = 1034031;
                    list.NewMod.CopyForms.IsWithForms = true;
                    Settle(w);
                });

                // 3.0.2: builder with the category picker, Categories window, Codes → Categories, condition tooltips.
                v302 = Version302Screens.Show(services, game, dialogs);

                // 3.1.0: main window (Export, Export as…, Ctrl+E), Settings' Export file, Save / Don't save / Cancel, summary.
                Version310Screens.Show(services, dialogs, _tmp);
            }
            catch (Exception e) { failure = e; }
            finally
            {
                PresentationTraceSources.DataBindingSource.Listeners.Remove(errors);
                ResourceAssemblyField.SetValue(null, previousResources);
                ResourceWrapperField.SetValue(null, previousWrapper);
                // Clear Application.Current: the view-models defer work to its dispatcher when there is one, and this
                // thread's dispatcher is gone after the test.
                typeof(Application).GetField("_appInstance", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                    .SetValue(null, null);
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException("UI test failed: " + failure);
        Assert.Empty(errors.Lines);
        Assert.Null(Application.Current);
        Version302Screens.CheckTips(v302.Mod, v302.Tips);
    }

    private static readonly System.Reflection.FieldInfo ResourceWrapperField =
        typeof(Application).Assembly.GetType("MS.Internal.AppModel.ResourceContainer")!
            .GetField("s_applicationResourceManagerWrapper", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

    private static readonly System.Reflection.FieldInfo ResourceAssemblyField =
        typeof(Application).GetField("_resourceAssembly", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }
}
