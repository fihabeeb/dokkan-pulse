using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.Tests;

public sealed class FakeDialogs : IDialogService
{
    public bool ConfirmAnswer { get; set; } = true;
    public List<string> Confirms { get; } = [];
    public List<string> Errors { get; } = [];

    public bool Confirm(string message, string title) { Confirms.Add(message); return ConfirmAnswer; }
    public void Error(string message) => Errors.Add(message);
    /// <summary>Answer to the next file / folder picker (null = Cancel); used once.</summary>
    public string? NextPick { get; set; }
    public List<string> OpenedFolders { get; } = [];

    public string? PickFile(string title, string filter, string? startPath) { var p = NextPick; NextPick = null; return p; }
    public string? PickFolder(string title, string? startFolder) { var p = NextPick; NextPick = null; return p; }
    public void OpenFolder(string folder) => OpenedFolders.Add(folder);

    /// <summary>What the "user" does in the condition builder; returns true for "Use these conditions".</summary>
    public Func<ConditionBuilderViewModel, bool>? OnConditionBuilder { get; set; }
    public List<ConditionBuilderViewModel> Builders { get; } = [];

    public bool ShowConditionBuilder(ConditionBuilderViewModel builder)
    {
        Builders.Add(builder);
        return OnConditionBuilder?.Invoke(builder) ?? false;
    }

    /// <summary>Answers to text prompts, in order; a null answer = Cancel. Empty queue = Cancel.</summary>
    public Queue<string?> TextAnswers { get; } = new();
    public List<string> TextPrompts { get; } = [];

    public string? AskText(string title, string prompt, string initial)
    {
        TextPrompts.Add(prompt);
        return TextAnswers.Count > 0 ? TextAnswers.Dequeue() : null;
    }

    /// <summary>What the "user" does in the templates list; returns true for Load.</summary>
    public Func<TemplatesViewModel, bool>? OnTemplates { get; set; }

    public bool ShowTemplates(TemplatesViewModel templates) => OnTemplates?.Invoke(templates) ?? false;

    // 3.1.0: export
    /// <summary>Answer to the next Save dialog (null = Cancel); used once. Where each Save dialog started.</summary>
    public string? NextSavePick { get; set; }
    public List<string?> SaveDialogStarts { get; } = [];

    public string? PickSaveFile(string title, string filter, string? startPath, bool askOverwrite)
    {
        SaveDialogStarts.Add(startPath);
        var p = NextSavePick;
        NextSavePick = null;
        return p;
    }

    /// <summary>Answer to Save / Don't save / Cancel; the questions asked.</summary>
    public SaveChoice SaveChoiceAnswer { get; set; } = SaveChoice.Cancel;
    public List<string> SaveQuestions { get; } = [];

    public SaveChoice AskSaveChanges(string message) { SaveQuestions.Add(message); return SaveChoiceAnswer; }

    public List<ExportSummaryViewModel> Summaries { get; } = [];
    public void ShowExportSummary(ExportSummaryViewModel summary) => Summaries.Add(summary);

    public List<string> ShownInFolder { get; } = [];
    public void ShowInFolder(string file) => ShownInFolder.Add(file);

    public List<string> Copied { get; } = [];
    public bool CopyText(string text) { Copied.Add(text); return true; }
}

/// <summary>
/// Drives the screens' view models in sandbox mode: a COPY of mine 2.sqlite, settings/mods.json/
/// backups in a temp folder, the real game DB and codes read-only. Real settings are never touched.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class ViewModelTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly AppServices _services;
    private readonly FakeDialogs _dialogs = new();
    private readonly string _realSettingsBefore;

    public ViewModelTests(GameDbFixture game)
    {
        _realSettingsBefore = File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "";
        var copy = TestFiles.CopyOfPatchDb(_tmp);
        _services = new AppServices(new StartupOptions(PatchDb: copy, Sandbox: _tmp.Combine("sandbox")),
            preloadedGame: game.Game);
    }

    public void Dispose()
    {
        var after = File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "";
        Assert.Equal(_realSettingsBefore, after);
        _tmp.Dispose();
    }

    private ModEditorViewModel NewModEditor(string passiveName = "Test Passive")
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = passiveName;
        list.NewMod.Description = "Line 1\nLine 2";
        list.NewMod.CreateCommand.Execute(null);
        Assert.NotNull(opened);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
    }

    private static void FillGuard(ModEditorViewModel vm)
    {
        vm.ExecTimingId = 1;
        vm.EfficacyId = 78;
        vm.TargetId = 1;
        vm.CalcOptionId = 0;
    }

    [Fact]
    public void Startup_in_sandbox_has_no_problems_and_opens_the_copy()
    {
        Assert.Empty(_services.Problems);
        Assert.NotNull(_services.Db);
        Assert.StartsWith(_tmp.Path, _services.PatchDbPath);
        Assert.StartsWith(_tmp.Path, _services.ModsFile);
        Assert.StartsWith(_tmp.Path, _services.BackupsFolder);
        Assert.True(File.Exists(_tmp.Combine("sandbox", "settings.json")));
    }

    [Fact]
    public void New_mod_suggests_a_free_id_and_refuses_clashing_ones()
    {
        var list = new ModsListViewModel(_services, _dialogs, _ => { });
        list.StartNewModCommand.Execute(null);
        var form = list.NewMod!;

        Assert.True(form.IdIsOk, form.CheckMessage);

        form.ModIdText = "100000";
        Assert.False(form.IdIsOk);
        Assert.Contains("can't be used", form.CheckMessage);
        Assert.NotNull(form.SuggestedId);

        form.ModIdText = "420000";
        Assert.False(form.IdIsOk);
        form.UseSuggestedCommand.Execute(null);
        Assert.True(form.IdIsOk);

        form.ModIdText = "12345";
        Assert.False(form.CreateCommand.CanExecute(null));
    }

    [Fact]
    public void Created_mod_appears_in_the_list_and_search_filters_it()
    {
        var editor = NewModEditor("Searchable Passive");
        var list = new ModsListViewModel(_services, _dialogs, _ => { });

        var row = Assert.Single(list.Mods);
        Assert.Equal(editor.ModId, row.ModId);
        Assert.Equal("Searchable Passive", row.PassiveName);

        list.SearchText = "searchable";
        Assert.Single(list.Mods);
        list.SearchText = "nothing like this";
        Assert.Empty(list.Mods);
        list.SearchText = editor.ModId.ToString();
        Assert.Single(list.Mods);
    }

    [Fact]
    public void Value_fields_relabel_for_the_chosen_efficacy()
    {
        var vm = NewModEditor();
        Assert.Equal("eff_value1", vm.EffValue1Label);

        vm.EfficacyId = 90;
        Assert.Equal("Percentage chance of critical hit", vm.EffValue1Label);
        Assert.Equal("% of ignored DEF", vm.EffValue2Label);
        Assert.Equal("not used", vm.EffValue3Label);
        Assert.Equal("not used", vm.EfficacyValuesLabel);
        Assert.False(vm.EffValue3Used);

        vm.EfficacyId = 16;
        Assert.Equal("Type", vm.EffValue1Label);
        Assert.Equal(5, vm.EffValue1Options.Count);
        vm.PickEffValue1Command.Execute(vm.EffValue1Options.Single(o => o.Text == "INT"));
        Assert.Equal("2", vm.EffValue1Text);
    }

    [Fact]
    public void Details_panel_follows_the_focused_field()
    {
        var vm = NewModEditor();

        vm.EfficacyId = 78;
        vm.FocusField(ModEditorViewModel.FieldEfficacy);
        Assert.Equal("78 – Guard Against All Attacks", vm.DetailsTitle);
        Assert.Contains(vm.DetailsSections, s => s.Heading == "Notes" && s.Text.StartsWith("Leave all 3 eff values at 0"));

        vm.EfficacyId = 16;
        vm.FocusField("eff_value1");
        var v1 = vm.DetailsSections.Single(s => s.Heading == "eff_value1");
        Assert.True(v1.Highlight);
        Assert.Contains("0 = AGL", v1.Text);
        // shown as a two-column table: value | meaning
        Assert.True(v1.HasRows);
        Assert.Contains(new DetailRow("0", "AGL"), v1.Rows!);

        vm.ExecTimingId = 17;
        vm.FocusField(ModEditorViewModel.FieldExecTiming);
        Assert.Equal("17 – Just after a revive", vm.DetailsTitle);
        Assert.Contains(vm.DetailsSections, s => s.Heading.Contains("Obsolete"));

        vm.TargetId = 0;
        vm.FocusField(ModEditorViewModel.FieldTarget);
        Assert.Equal("0 – None", vm.DetailsTitle);

        vm.ConditionsText = "2122|999999999";
        vm.FocusField(ModEditorViewModel.FieldConditions);
        var used = vm.DetailsSections.Single(s => s.Heading == "Conditions used").Text;
        Assert.Contains("2122 – ", used);
        Assert.Contains("[built-in]", used);
        Assert.Contains("⚠ 999999999 – doesn't exist", used);

        vm.EfficacyId = 103;
        vm.FocusField(ModEditorViewModel.FieldEfficacy);
        var bp = vm.DetailsSections.Single(s => s.Heading == "battle_params");
        Assert.Contains("Maximum Turns", bp.Text);
        Assert.True(bp.HasRows);
        Assert.Contains(bp.Rows!, r => !r.IsGroup && r.Text.Contains("Maximum Turns"));

        // fields without options stay plain text
        vm.FocusField("turn");
        Assert.All(vm.DetailsSections, s => Assert.False(s.HasRows));
    }

    [Fact]
    public void Missing_or_bad_fields_are_explained_and_nothing_is_written()
    {
        var vm = NewModEditor();
        vm.ExecTimingId = null;                           // emptied by hand (the form starts at 1)
        vm.TurnText = "abc";
        vm.EfficacyValuesText = "{oops";
        vm.ConditionsText = "1|2&3";

        vm.AddNewCommand.Execute(null);

        Assert.True(vm.MessageIsError);
        Assert.Contains("Choose exec_timing_type.", vm.Message);
        Assert.Contains("Choose efficacy_type.", vm.Message);
        Assert.Contains("turn must be a whole number.", vm.Message);
        Assert.Contains("efficacy_values isn't valid JSON.", vm.Message);
        Assert.Contains("brackets", vm.Message);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void Ctrl_S_adds_a_new_row_or_saves_the_edited_one()
    {
        var vm = NewModEditor();
        FillGuard(vm);
        vm.SaveOrAdd();                                   // new form → add
        Assert.Single(vm.Rows);
        Assert.Null(vm.EditingId);

        vm.SelectedRow = vm.Rows[0];
        vm.EffValue1Text = "40";
        vm.SaveOrAdd();                                   // editing → save, no extra row
        Assert.Single(vm.Rows);
        Assert.Equal(40, vm.Rows[0].Row.EffValue1);
        Assert.Equal($"Saved passive {vm.Rows[0].Id}.", vm.Message);
    }

    [Fact]
    public void Add_edit_and_delete_rows_entirely_in_the_editor()
    {
        var vm = NewModEditor();
        long Id(int n) => IdAllocator.IdFor(vm.ModId, n);
        Assert.Equal($"New passive (will be {Id(0)})", vm.FormTitle);

        // add three rows; the form keeps its values between adds
        FillGuard(vm);
        vm.AddNewCommand.Execute(null);
        Assert.Equal($"Added passive {Id(0)}.", vm.Message);
        vm.EfficacyId = 90; vm.EffValue1Text = "50"; vm.ConditionsText = "2122";
        vm.AddNewCommand.Execute(null);
        vm.EfficacyId = 13; vm.EffValue1Text = "30"; vm.ConditionsText = "2123 | 2124";
        vm.AddNewCommand.Execute(null);

        Assert.False(vm.MessageIsError, vm.Message);
        Assert.Equal([Id(0), Id(1), Id(2)], vm.Rows.Select(r => r.Id));
        Assert.Equal("78 – Guard Against All Attacks", vm.Rows[0].Effect);
        Assert.Equal("1 – At the start of turn", vm.Rows[0].Timing);
        Assert.Equal("2122", vm.Rows[1].Conditions);
        Assert.Equal("2123|2124", vm.Rows[2].Conditions);
        Assert.All(vm.Rows, r => Assert.Equal("Test Passive", r.Row.Name));

        // select → edit
        vm.SelectedRow = vm.Rows[1];
        Assert.Equal(Id(1), vm.EditingId);
        Assert.Equal(90, vm.EfficacyId);
        Assert.Equal("50", vm.EffValue1Text);
        Assert.Equal("2122", vm.ConditionsText);
        vm.EffValue1Text = "70";
        vm.ConditionsText = "";
        vm.SaveChangesCommand.Execute(null);
        Assert.Equal($"Saved passive {Id(1)}.", vm.Message);
        Assert.Equal(70, vm.Rows[1].Row.EffValue1);
        Assert.Null(vm.Rows[1].Row.CausalityConditions);
        Assert.Equal(Id(1), vm.EditingId);   // still editing the same row

        // delete (confirmed)
        vm.DeleteCommand.Execute(null);
        Assert.Contains($"Delete passive {Id(1)}", _dialogs.Confirms.Single());
        Assert.Equal([Id(0), Id(2)], vm.Rows.Select(r => r.Id));
        Assert.Null(vm.EditingId);
        Assert.Equal($"New passive (will be {Id(3)})", vm.FormTitle);   // gaps aren't reused
    }

    [Fact]
    public void Declining_delete_keeps_the_row()
    {
        var vm = NewModEditor();
        FillGuard(vm);
        vm.AddNewCommand.Execute(null);
        vm.SelectedRow = vm.Rows[0];
        _dialogs.ConfirmAnswer = false;

        vm.DeleteCommand.Execute(null);

        Assert.Single(vm.Rows);
    }

    [Fact]
    public void Unknown_condition_is_refused_with_a_message()
    {
        var vm = NewModEditor();
        FillGuard(vm);
        vm.ConditionsText = "999999999";

        vm.AddNewCommand.Execute(null);

        Assert.True(vm.MessageIsError);
        Assert.Contains("doesn't exist", vm.Message);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void Saving_mod_details_renames_every_row()
    {
        var vm = NewModEditor();
        FillGuard(vm);
        vm.AddNewCommand.Execute(null);
        vm.AddNewCommand.Execute(null);
        Assert.False(vm.ModDetailsDirty);

        vm.PassiveName = "Renamed";
        vm.DisplayName = "My renamed mod";
        Assert.True(vm.ModDetailsDirty);
        vm.SaveModDetailsCommand.Execute(null);

        Assert.False(vm.ModDetailsDirty);
        Assert.All(vm.Rows, r => Assert.Equal("Renamed", r.Row.Name));
        Assert.Equal("My renamed mod", _services.Db!.Mods.Single().DisplayName);
        Assert.Equal("Line 1\r\nLine 2", _services.Db.GetSet(vm.ModId)!.ItemizedDescription);
    }

    [Fact]
    public void Leaving_with_unsaved_mod_details_asks_first()
    {
        var backCalled = false;
        var editorId = NewModEditor().ModId;
        var vm = new ModEditorViewModel(_services, _dialogs, editorId, () => backCalled = true);
        vm.PassiveName = "changed";
        _dialogs.ConfirmAnswer = false;

        vm.BackCommand.Execute(null);

        Assert.False(backCalled);
        Assert.Contains("aren't saved", _dialogs.Confirms.Single());
    }

    /// <summary>An editor with two rows, editing the first one.</summary>
    private ModEditorViewModel EditingFirstOfTwo()
    {
        var vm = NewModEditor();
        FillGuard(vm);
        vm.AddNewCommand.Execute(null);
        FillGuard(vm);                                    // the form went back to the defaults
        vm.EffValue1Text = "5";
        vm.AddNewCommand.Execute(null);
        vm.SelectedRow = vm.Rows[0];
        Assert.Equal(vm.Rows[0].Id, vm.EditingId);
        Assert.False(vm.HasUnsavedRowChanges);
        return vm;
    }

    [Fact]
    public void Switching_rows_without_changes_does_not_ask()
    {
        var vm = EditingFirstOfTwo();
        vm.SelectedRow = vm.Rows[1];
        Assert.Empty(_dialogs.Confirms);
        Assert.Equal(vm.Rows[1].Id, vm.EditingId);
        Assert.Equal("5", vm.EffValue1Text);
    }

    [Fact]
    public void Switching_rows_with_unsaved_changes_asks_and_declining_keeps_the_edit()
    {
        var vm = EditingFirstOfTwo();
        var first = vm.Rows[0];
        vm.EffValue1Text = "99";
        Assert.True(vm.HasUnsavedRowChanges);
        _dialogs.ConfirmAnswer = false;

        vm.SelectedRow = vm.Rows[1];

        Assert.Equal($"Passive {first.Id} has unsaved changes. Discard them?", _dialogs.Confirms.Single());
        Assert.Equal(first.Id, vm.EditingId);
        Assert.Equal(first.Id, vm.SelectedRow!.Id);   // selection put back on the edited row
        Assert.Equal("99", vm.EffValue1Text);         // edit kept
    }

    [Fact]
    public void Switching_rows_and_confirming_discards_the_edit()
    {
        var vm = EditingFirstOfTwo();
        vm.EffValue1Text = "99";

        vm.SelectedRow = vm.Rows[1];

        Assert.Single(_dialogs.Confirms);
        Assert.Equal(vm.Rows[1].Id, vm.EditingId);
        Assert.Equal("5", vm.EffValue1Text);
        Assert.Equal(0, _services.Db!.GetPassive(vm.Rows[0].Id)!.EffValue1);   // nothing was saved
    }

    [Fact]
    public void Clear_and_back_ask_before_discarding()
    {
        var backCalled = false;
        var vm = EditingFirstOfTwo();
        var vm2 = new ModEditorViewModel(_services, _dialogs, vm.ModId, () => backCalled = true);
        vm2.SelectedRow = vm2.Rows[0];
        vm2.ConditionsText = "2122";
        _dialogs.ConfirmAnswer = false;

        vm2.ClearCommand.Execute(null);
        Assert.Equal("2122", vm2.ConditionsText);
        Assert.NotNull(vm2.EditingId);

        vm2.BackCommand.Execute(null);
        Assert.False(backCalled);
        Assert.Equal(2, _dialogs.Confirms.Count);

        _dialogs.ConfirmAnswer = true;
        vm2.ClearCommand.Execute(null);
        Assert.Null(vm2.EditingId);
        Assert.Equal("", vm2.ConditionsText);
    }

    [Fact]
    public void After_saving_there_is_nothing_to_discard()
    {
        var vm = EditingFirstOfTwo();
        vm.EffValue1Text = "99";
        vm.SaveChangesCommand.Execute(null);

        Assert.False(vm.HasUnsavedRowChanges);
        vm.SelectedRow = vm.Rows[1];
        Assert.Empty(_dialogs.Confirms);
    }

    [Fact]
    public void Saving_mod_details_keeps_unsaved_row_edits()
    {
        var vm = EditingFirstOfTwo();
        vm.EffValue1Text = "99";
        vm.PassiveName = "Renamed";

        vm.SaveModDetailsCommand.Execute(null);

        Assert.Equal("99", vm.EffValue1Text);
        Assert.True(vm.HasUnsavedRowChanges);
        Assert.Equal(vm.Rows[0].Id, vm.SelectedRow!.Id);
    }

    [Fact]
    public void Save_changes_without_changes_does_nothing()
    {
        var vm = EditingFirstOfTwo();
        var id = vm.Rows[0].Id;
        var before = _services.Db!.GetPassive(id)!;
        var backups = Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length;

        vm.EffValue1Text = "00";                 // same number, different text
        vm.SaveChangesCommand.Execute(null);

        Assert.Equal($"No changes to save in passive {id}.", vm.Message);
        Assert.False(vm.MessageIsError);
        Assert.Equal(before, _services.Db.GetPassive(id));
        Assert.Equal(backups, Directory.GetFiles(_services.BackupsFolder, "*.sqlite").Length);
        Assert.False(vm.HasUnsavedRowChanges);
    }

    [Fact]
    public void A_new_row_form_never_asks()
    {
        var vm = NewModEditor();
        FillGuard(vm);
        vm.ClearCommand.Execute(null);
        vm.BackCommand.Execute(null);
        Assert.Empty(_dialogs.Confirms);
    }

    [Fact]
    public void Codes_lists_are_available_to_the_dropdowns()
    {
        var vm = NewModEditor();
        Assert.Equal(90, vm.Efficacies!.Entries.Count);
        Assert.Equal(78, vm.Efficacies.Search("guard against")[0].Id);
        Assert.True(vm.ExecTimings!.Find(17)!.IsObsolete);
        Assert.Equal(CodeList.TargetNone, vm.Targets!.Find(0));
    }

    [Fact]
    public void Top_bar_shows_file_names_and_status()
    {
        var main = new MainViewModel(_services, _dialogs);
        Assert.Equal(Path.GetFileName(_services.PatchDbPath), main.PatchDbFileName);
        Assert.Equal(Path.GetFileName(_services.GameDbPath), main.GameDbFileName);
        Assert.True(main.PatchDbOk);
        Assert.True(main.GameDbOk);
        Assert.Equal("Opened", main.PatchDbStatus);
        Assert.Equal("Opened (read-only)", main.GameDbStatus);
    }

    [Fact]
    public void Chip_status_says_problem_when_the_patches_db_is_missing()
    {
        var services = new AppServices(new StartupOptions(PatchDb: _tmp.Combine("missing.sqlite"), Sandbox: _tmp.Combine("sandbox2")),
            preloadedGame: _services.Game);
        var main = new MainViewModel(services, _dialogs);
        Assert.False(main.PatchDbOk);
        Assert.Equal("Problem – see the red bar", main.PatchDbStatus);
        Assert.False(File.Exists(_tmp.Combine("missing.sqlite")));
    }

    [Fact]
    public void Mod_rows_show_a_title_and_row_count()
    {
        Assert.Equal("Shown", new ModRow(100040, "Shown", "Passive", 1, "", true).Title);
        Assert.Equal("Passive", new ModRow(100040, " ", "Passive", 1, "", true).Title);
        Assert.Equal("Mod 100040", new ModRow(100040, "", "", 0, "", false).Title);
        Assert.Equal("1 passive row", new ModRow(100040, "", "", 1, "", true).PassiveCountText);
        Assert.Equal("3 passive rows", new ModRow(100040, "", "", 3, "", true).PassiveCountText);
    }

    [Fact]
    public void Window_title_follows_the_page_and_the_saved_display_name()
    {
        var editor = NewModEditor("Title Passive");
        var main = new MainViewModel(_services, _dialogs);
        Assert.Equal("Dokkan Pulse", main.WindowTitle);

        main.OpenMod(editor.ModId);
        var opened = Assert.IsType<ModEditorViewModel>(main.CurrentPage);
        var expectedName = string.IsNullOrWhiteSpace(opened.DisplayName) ? "Title Passive" : opened.DisplayName;
        Assert.Equal($"Dokkan Pulse – {expectedName} ({editor.ModId})", main.WindowTitle);

        var changes = new List<string?>();
        main.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        opened.DisplayName = "Typed Not Saved";
        Assert.Equal($"Dokkan Pulse – {expectedName} ({editor.ModId})", main.WindowTitle);

        opened.SaveModDetailsCommand.Execute(null);
        Assert.Equal($"Dokkan Pulse – Typed Not Saved ({editor.ModId})", main.WindowTitle);
        Assert.Contains(nameof(MainViewModel.WindowTitle), changes);

        main.ShowModsList();
        Assert.Equal("Dokkan Pulse", main.WindowTitle);
    }
}
