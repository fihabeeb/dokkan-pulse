using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DokkanPulse.App.Services;
using DokkanPulse.Core.Codes;
using DokkanPulse.Core.Templates;

namespace DokkanPulse.App.ViewModels;

/// <summary>A template in the list, with its main codes in plain words.</summary>
public sealed record TemplateItem(PassiveTemplate Template, string Summary, string Details)
{
    public string Name => Template.Name;
}

/// <summary>
/// The templates list: search by name, load one into the passive form, rename, delete (with confirmation).
/// Templates live in templates.json (app_data, or the sandbox folder), never in the patches DB.
/// </summary>
public sealed partial class TemplatesViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly IDialogService _dialogs;
    private int _total;

    public TemplatesViewModel(AppServices services, IDialogService dialogs)
    {
        _services = services;
        _dialogs = dialogs;
        Refresh();
    }

    private TemplateStore Store => _services.Templates;
    private CodeLibrary Codes => _services.Codes;

    public ObservableCollection<TemplateItem> Items { get; } = [];

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    partial void OnQueryChanged(string value) => Refresh();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadCommand), nameof(RenameCommand), nameof(DeleteCommand))]
    public partial TemplateItem? Selected { get; set; }

    /// <summary>"3 templates", or "1 of 3 templates" while searching.</summary>
    public string CountText => Query.Trim().Length == 0
        ? (_total == 1 ? "1 template" : $"{_total} templates")
        : $"{Items.Count} of {_total} templates";

    /// <summary>Shown when there's nothing to list.</summary>
    public string EmptyText => _total == 0
        ? "No templates yet. Use \"Save as template…\" in the passive form to save one."
        : "No template names match the search.";

    public bool IsEmpty => Items.Count == 0;

    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool MessageIsError { get; set; }

    /// <summary>The template to load when the window closes with Load.</summary>
    public PassiveTemplate? Result { get; private set; }

    public event Action<bool>? CloseRequested;

    private void Refresh(string? select = null)
    {
        var keep = select ?? Selected?.Name;
        Items.Clear();
        try
        {
            _total = Store.Load().Count;
            foreach (var t in Store.Search(Query)) Items.Add(ToItem(t));
        }
        catch (TemplateException ex)
        {
            _total = 0;
            Show(ex.Message, isError: true);
        }
        Selected = keep == null ? Items.FirstOrDefault() : Items.FirstOrDefault(i => TemplateStore.SameName(i.Name, keep)) ?? Items.FirstOrDefault();
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private TemplateItem ToItem(PassiveTemplate t)
    {
        string Named(CodeList? list, long id) => list?.Find(id)?.Display ?? $"{id} – (not in the codes file)";
        var efficacy = Named(Codes.Has(CodeKind.Efficacy) ? Codes.Efficacies : null, t.EfficacyType);
        var timing = Named(Codes.Has(CodeKind.ExecTiming) ? Codes.ExecTimings : null, t.ExecTimingType);
        var target = Named(Codes.Has(CodeKind.Target) ? Codes.Targets : null, t.TargetType);
        var count = t.ConditionCount;
        var conditions = count switch { 0 => "no conditions", 1 => "1 condition", _ => $"{count} conditions" };
        var details = $"{timing} · {target} · turn {t.Turn} · {t.Probability}% · {conditions}" +
                      (t.Saved.Length > 0 ? $" · saved {t.Saved}" : "");
        return new TemplateItem(t, efficacy, details);
    }

    private bool HasSelection => Selected != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Load()
    {
        if (Selected == null) return;
        Result = Selected.Template;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Rename()
    {
        if (Selected is not { } item) return;
        var name = _dialogs.AskText("Rename template", $"New name for \"{item.Name}\":", item.Name);
        if (name == null || name.Trim() == item.Name) return;
        try
        {
            Store.Rename(item.Name, name);
            Refresh(select: name.Trim());
            Show($"Renamed to \"{name.Trim()}\".", isError: false);
        }
        catch (Exception ex) when (ex is TemplateException or IOException or UnauthorizedAccessException)
        {
            Show(ex.Message, isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        if (Selected is not { } item) return;
        if (!_dialogs.Confirm($"Delete the template \"{item.Name}\"?\n(Rows already added from it aren't changed.)", "Delete template"))
            return;
        try
        {
            Store.Delete(item.Name);
            Refresh();
            Show($"Deleted \"{item.Name}\".", isError: false);
        }
        catch (Exception ex) when (ex is TemplateException or IOException or UnauthorizedAccessException)
        {
            Show(ex.Message, isError: true);
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(false);

    private void Show(string message, bool isError)
    {
        MessageIsError = isError;
        Message = message;
    }
}
