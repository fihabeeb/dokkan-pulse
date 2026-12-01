using CommunityToolkit.Mvvm.ComponentModel;
using DokkanPulse.App.Services;
using DokkanPulse.Core.Conditions;
using DokkanPulse.Core.Data;

namespace DokkanPulse.App.ViewModels;

/// <summary>
/// A causality_conditions field: the editable text (IDs with &amp; / |, new1 … for new conditions),
/// the new conditions it creates, the condition builder, the preview and the details-panel text.
/// Works like the passive form's conditions.
/// </summary>
public sealed partial class ConditionField(AppServices services, IDialogService dialogs, long modId) : ObservableObject
{
    private readonly ConditionDescriber _describer = new(services, modId);
    private List<CausalityInput> _new = [];

    [ObservableProperty] public partial string Text { get; set; } = "";

    partial void OnTextChanged(string value) => OnPropertyChanged(nameof(Preview));

    public IReadOnlyList<CausalityInput> NewConditions => _new;

    /// <summary>Text + new conditions together (e.g. from the builder).</summary>
    public void Set(string text, IReadOnlyList<CausalityInput> newConditions)
    {
        _new = [.. newConditions];
        Text = text;
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(NewConditions));
    }

    /// <summary>A saved column value into the field (real IDs, nothing new pending). Broken JSON is shown as-is.</summary>
    public void Load(string? column)
    {
        string text;
        try
        {
            var node = string.IsNullOrWhiteSpace(column) ? null : ConditionExpression.FromColumnValue(column);
            text = node == null ? "" : ConditionExpression.ToSource(node);
        }
        catch (ConditionFormatException) { text = column ?? ""; }
        Set(text, []);
    }

    /// <summary>Opens the builder; true if its result was used.</summary>
    public bool OpenBuilder()
    {
        var builder = new ConditionBuilderViewModel(services, modId, Text, _new);
        if (!dialogs.ShowConditionBuilder(builder) || builder.Result is not { } result) return false;
        Set(result.Text, result.NewConditions);
        return true;
    }

    /// <summary>The tree (new conditions as -1, -2 … in order of use) and the new conditions it uses; throws ConditionFormatException.</summary>
    public (ConditionNode? Node, List<CausalityInput> New) Read()
    {
        var node = ConditionExpression.ParseEditable(Text);
        var used = node?.Ids().Where(id => id < 0).Distinct().OrderByDescending(id => id).ToList() ?? [];
        foreach (var id in used)
            if ((int)-id > _new.Count)
                throw new ConditionFormatException(ConditionProblem.BadSource,
                    $"{ConditionExpression.NewToken(id)} isn't defined. Add new conditions with the Builder.");
        var renumber = used.Select((old, i) => (old, now: -(long)(i + 1))).ToDictionary(p => p.old, p => p.now);
        return (node?.MapIds(id => id < 0 ? renumber[id] : id), used.Select(id => _new[(int)-id - 1]).ToList());
    }

    /// <summary>A snapshot for unsaved-change checks.</summary>
    public string Snapshot => Text.Trim() + "|" + string.Join(";", _new);

    public string Preview
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Text)) return "No conditions (NULL).";
            try
            {
                var (node, _) = Read();
                var predicted = _describer.PredictIds(node);
                return ConditionExpression.ToColumnValue(node!.MapIds(id => id < 0 ? predicted[id] : id))!;
            }
            catch (ConditionFormatException ex) { return "⚠ " + ex.Message; }
        }
    }

    public IReadOnlyList<DetailSection> Details()
    {
        var sections = new List<DetailSection>
        {
            new("How to write conditions",
                "Same as passives: click Builder… or type condition IDs joined with & (AND) or | (OR), brackets for groups. " +
                "new1, new2 … are new conditions made in the builder; they get the mod's next condition IDs when saved. Blank = none (NULL)."),
        };
        if (string.IsNullOrWhiteSpace(Text)) return sections;
        try
        {
            var (node, created) = Read();
            var predicted = _describer.PredictIds(node);
            sections.Add(new DetailSection("Conditions used",
                string.Join("\n", node!.Ids().Distinct().Select(id => _describer.Describe(id, created, predicted).Display))));
            sections.Add(new DetailSection("Will be saved as", Preview));
        }
        catch (ConditionFormatException ex) { sections.Add(new DetailSection("⚠ Problem", ex.Message, true)); }
        return sections;
    }
}
