using System.Text;
using DokkanPulse.App.Services;
using DokkanPulse.App.ViewModels;
using DokkanPulse.Core;
using DokkanPulse.Core.Codes;

namespace DokkanPulse.Tests;

/// <summary>
/// The Codes screen and the Settings screen (milestone 8), in a sandbox on a COPY of the patches DB
/// and a COPY of the codes folder. The real codes, settings and DBs are never touched.
/// </summary>
[Collection(GameDbCollection.Name)]
public sealed class CodesAndSettingsTests : IDisposable
{
    private readonly TempFolder _tmp = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly string _codes;
    private readonly string _patchCopy;
    private readonly GameDbFixture _game;
    private readonly Dictionary<string, byte[]> _realCodesBefore;
    private readonly string _realSettingsBefore;
    private AppServices _services;

    public CodesAndSettingsTests(GameDbFixture game)
    {
        _game = game;
        _realCodesBefore = Directory.GetFiles(TestFiles.RealCodesFolder).ToDictionary(f => f, File.ReadAllBytes);
        _realSettingsBefore = File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "";
        _codes = TestFiles.CopyOfCodesFolder(_tmp);
        _patchCopy = TestFiles.CopyOfPatchDb(_tmp);
        _services = Start();
        _services.UseCodesFolder(_codes);
    }

    /// <summary>A fresh start of the app on the same copy and sandbox (like closing and reopening it).</summary>
    private AppServices Start() =>
        new(new StartupOptions(PatchDb: _patchCopy, Sandbox: _tmp.Combine("sandbox")), preloadedGame: _game.Game);

    public void Dispose()
    {
        foreach (var (file, bytes) in _realCodesBefore) Assert.Equal(bytes, File.ReadAllBytes(file));
        var after = File.Exists(TestFiles.RealPaths.SettingsFile) ? File.ReadAllText(TestFiles.RealPaths.SettingsFile) : "";
        Assert.Equal(_realSettingsBefore, after);
        _tmp.Dispose();
    }

    private string CodeFile(CodeKind kind) => Path.Combine(_codes, CodeLibrary.FileNames[kind]);

    private static string[] Lines(string path) => Encoding.UTF8.GetString(File.ReadAllBytes(path)).Split('\n');

    private CodesViewModel Codes(CodeKind kind)
    {
        var vm = new CodesViewModel(_services, _dialogs, () => { });
        Assert.True(vm.TrySelectList(vm.Lists.First(l => l.Kind == kind)));
        return vm;
    }

    private ModEditorViewModel NewModEditor(string passiveName = "Codes Test")
    {
        long? opened = null;
        var list = new ModsListViewModel(_services, _dialogs, id => opened = id);
        list.StartNewModCommand.Execute(null);
        list.NewMod!.PassiveName = passiveName;
        list.NewMod.CreateCommand.Execute(null);
        return new ModEditorViewModel(_services, _dialogs, opened!.Value, () => { });
    }

    // ------------------------------------------------------------------ Codes screen

    [Fact]
    public void Renaming_a_code_changes_only_its_line_and_the_dropdown_at_once()
    {
        var before = Lines(CodeFile(CodeKind.Efficacy));
        var pickerList = _services.Codes.Efficacies;          // what the dropdowns are bound to
        var changed = 0;
        pickerList.Changed += (_, _) => changed++;

        var vm = Codes(CodeKind.Efficacy);
        vm.SelectedEntry = vm.Items.First(e => e.Id == 78);
        Assert.Equal("efficacy type 78", vm.FormTitle);
        Assert.Equal(["eff_value1", "eff_value2", "eff_value3", "efficacy_values"], vm.ValueFields.Select(v => v.Column));
        vm.Name = "Guard Against All Attacks (edited)";
        Assert.True(vm.HasUnsavedChanges);
        vm.SaveCommand.Execute(null);

        Assert.False(vm.MessageIsError, vm.Message);
        Assert.Equal("Saved efficacy type 78.", vm.Message);
        var after = Lines(CodeFile(CodeKind.Efficacy));
        Assert.Equal(before.Length, after.Length);
        var diff = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        var line = Assert.Single(diff);
        Assert.StartsWith("78\tGuard Against All Attacks (edited)\t", after[line]);
        Assert.Equal(before[line].Split('\t').Skip(2), after[line].Split('\t').Skip(2));   // rest of the line as it was

        Assert.Equal("Guard Against All Attacks (edited)", pickerList.Find(78)!.Name);     // same list object: dropdowns see it
        Assert.True(changed > 0);
        Assert.True(vm.CodesChanged);
        Assert.False(vm.HasUnsavedChanges);
    }

    [Fact]
    public void Saving_without_changes_leaves_the_file_byte_identical()
    {
        var before = File.ReadAllBytes(CodeFile(CodeKind.ExecTiming));
        var vm = Codes(CodeKind.ExecTiming);
        vm.SelectedEntry = vm.Items.First(e => e.Id == 14);
        vm.SaveCommand.Execute(null);
        Assert.Equal("No changes to save.", vm.Message);
        Assert.Equal(before, File.ReadAllBytes(CodeFile(CodeKind.ExecTiming)));
    }

    [Fact]
    public void Adding_target_type_11_shows_it_in_the_target_dropdown()
    {
        Assert.Null(_services.Codes.Targets.Find(11));
        var vm = Codes(CodeKind.Target);
        vm.NewCodeCommand.Execute(null);
        Assert.True(vm.IsNew);
        Assert.Equal(_services.Codes.Targets.NextFreeId().ToString(), vm.IdText);

        vm.IdText = "11";
        vm.Name = "Target 11 (used by efficacy 125 and 126)";
        vm.Notes = "Added in Dokkan Pulse";
        vm.SaveCommand.Execute(null);

        Assert.Equal("Added target type 11.", vm.Message);
        Assert.False(vm.IsNew);
        var added = _services.Codes.Targets.Find(11);
        Assert.NotNull(added);
        Assert.Equal("Target 11 (used by efficacy 125 and 126)", added.Name);
        Assert.Contains(Lines(CodeFile(CodeKind.Target)), l => l.StartsWith("11\tTarget 11 (used by efficacy 125 and 126)\tAdded in Dokkan Pulse"));

        // what the passive form's target picker searches
        var editor = NewModEditor();
        Assert.Contains(editor.Targets!.Search("11"), e => e.Id == 11);

        // an ID that's taken is refused
        vm.NewCodeCommand.Execute(null);
        vm.IdText = "1";
        vm.Name = "Duplicate";
        vm.SaveCommand.Execute(null);
        Assert.True(vm.MessageIsError);
        Assert.Contains("already exists", vm.Message);
        Assert.NotEqual("Duplicate", _services.Codes.Targets.Find(1)!.Name);
    }

    [Fact]
    public void Marking_a_code_obsolete_greys_it_out_after_saving()
    {
        var vm = Codes(CodeKind.ExecTiming);
        vm.SelectedEntry = vm.Items.First(e => e.Id == 15);
        Assert.False(vm.FormIsObsolete);
        vm.MarkObsoleteCommand.Execute(null);
        Assert.True(vm.FormIsObsolete);
        Assert.False(vm.MarkObsoleteCommand.CanExecute(null));
        Assert.False(_services.Codes.ExecTimings.Find(15)!.IsObsolete);   // not written yet
        vm.SaveCommand.Execute(null);
        Assert.True(_services.Codes.ExecTimings.Find(15)!.IsObsolete);

        // causality has no notes: the name gets the marker
        var c = Codes(CodeKind.Causality);
        c.SelectedEntry = c.Items.First(e => !e.IsObsolete);
        c.MarkObsoleteCommand.Execute(null);
        Assert.EndsWith("(obsolete)", c.Name);
    }

    [Fact]
    public void Edits_made_in_notepad_are_kept_and_a_clash_on_the_same_code_asks_first()
    {
        var vm = Codes(CodeKind.CalcOption);
        vm.SelectedEntry = vm.Items.First(e => e.Id == 2);
        vm.Description = "Edited in the app";

        // meanwhile, in Notepad: another code's line and then this code's line change
        var path = CodeFile(CodeKind.CalcOption);
        var text = File.ReadAllText(path);
        var other = _services.Codes.CalcOptions.Find(4)!;
        File.WriteAllText(path, text.Replace($"4\t{other.Name}\t", $"4\t{other.Name} (notepad)\t"));

        vm.SaveCommand.Execute(null);
        Assert.Equal("Saved calc option 2.", vm.Message);
        Assert.Equal($"{other.Name} (notepad)", _services.Codes.CalcOptions.Find(4)!.Name);   // not lost
        Assert.Equal("Edited in the app", _services.Codes.CalcOptions.Find(2)!.Description);

        // now the same code is changed outside the app after loading it: asks; No keeps the file's version
        vm.Description = "Second edit";
        File.WriteAllText(path, File.ReadAllText(path).Replace("Edited in the app", "Changed in notepad"));
        _dialogs.ConfirmAnswer = false;
        vm.SaveCommand.Execute(null);
        Assert.Contains("changed outside the app", _dialogs.Confirms[^1]);
        Assert.Contains("Changed in notepad", File.ReadAllText(path));
    }

    [Fact]
    public void Unsaved_code_edits_are_asked_about_and_the_app_added_target_0_is_read_only()
    {
        var vm = Codes(CodeKind.Target);
        vm.SelectedEntry = vm.Items.First(e => e.Id == 1);
        vm.Name = "changed";

        _dialogs.ConfirmAnswer = false;
        vm.SelectedEntry = vm.Items.First(e => e.Id == 2);
        Assert.Equal("changed", vm.Name);                     // stayed
        Assert.False(vm.TrySelectList(vm.Lists[0]));

        _dialogs.ConfirmAnswer = true;
        vm.SelectedEntry = vm.Items.First(e => e.Id == 0);
        Assert.True(vm.IsSynthetic);
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Contains("added by the app", vm.FormTitle);
    }

    [Fact]
    public void Battle_params_can_be_viewed_but_not_edited()
    {
        var vm = new CodesViewModel(_services, _dialogs, () => { });
        Assert.True(vm.TrySelectList(vm.Lists.Single(l => l.IsBattleParams)));
        Assert.True(vm.IsBattleParams);
        Assert.False(vm.IsCodeList);
        Assert.Equal(File.ReadAllText(Path.Combine(_codes, CodeLibrary.BattleParamsFileName)), vm.BattleParamsText);
        Assert.False(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void Going_to_codes_from_a_mod_and_back_keeps_the_mod_and_shows_the_new_names()
    {
        var main = new MainViewModel(_services, _dialogs);
        var editor = NewModEditor();
        main.CurrentPage = editor;
        editor.ExecTimingId = 1; editor.EfficacyId = 78; editor.TargetId = 1; editor.CalcOptionId = 0;
        editor.AddNewCommand.Execute(null);
        editor.TurnText = "5";                                 // an unsaved edit in the form

        main.ShowCodesCommand.Execute(null);
        var codes = Assert.IsType<CodesViewModel>(main.CurrentPage);
        codes.SelectedEntry = codes.Items.First(e => e.Id == 78);
        codes.Name = "Guard (renamed)";
        codes.SaveCommand.Execute(null);
        codes.BackCommand.Execute(null);

        Assert.Same(editor, main.CurrentPage);
        Assert.Equal("5", editor.TurnText);
        Assert.Equal("78 – Guard (renamed)", editor.Rows[0].Effect);
    }

    // ------------------------------------------------------------------ Settings screen

    private SettingsViewModel Settings(MainViewModel? main = null)
    {
        main ??= new MainViewModel(_services, _dialogs);
        main.ShowSettingsCommand.Execute(null);
        return Assert.IsType<SettingsViewModel>(main.CurrentPage);
    }

    [Fact]
    public void Backup_count_is_saved_and_the_next_saves_keep_that_many()
    {
        var settings = Settings();
        settings.BackupCountText = "0";
        settings.SaveBackupCountCommand.Execute(null);
        Assert.True(settings.MessageIsError);
        settings.BackupCountText = "abc";
        settings.SaveBackupCountCommand.Execute(null);
        Assert.True(settings.MessageIsError);
        Assert.Equal(AppSettings.DefaultBackupCount, _services.BackupCount);

        settings.BackupCountText = "2";
        settings.SaveBackupCountCommand.Execute(null);
        Assert.False(settings.MessageIsError, settings.Message);
        Assert.Contains("\"backupCount\": 2", File.ReadAllText(_tmp.Combine("sandbox", "settings.json")));

        _services = Start();                                  // reopened: still 2
        Assert.Equal(2, _services.BackupCount);

        var editor = NewModEditor("Backups");
        for (var i = 0; i < 4; i++)
        {
            editor.ExecTimingId = 1; editor.EfficacyId = 78; editor.TargetId = 1; editor.CalcOptionId = 0;
            editor.AddNewCommand.Execute(null);
        }
        Assert.Equal(4, editor.Rows.Count);
        var name = Path.GetFileNameWithoutExtension(_patchCopy);
        Assert.Equal(2, Directory.GetFiles(_services.BackupsFolder, name + "*.sqlite").Length);
    }

    [Fact]
    public void Settings_screen_shows_paths_and_opens_the_backups_folder()
    {
        var settings = Settings();
        Assert.Equal(_patchCopy, settings.PatchDbPath);
        Assert.Contains("command line", settings.PatchDbNote);      // --patch-db: not saved
        Assert.Contains("Saved in settings.json as:", settings.GameDbNote);
        Assert.Equal(_codes, settings.CodesFolder);
        Assert.Contains("sandbox", settings.BackupsFolderNote);

        settings.OpenBackupsFolderCommand.Execute(null);
        Assert.Equal([_services.BackupsFolder], _dialogs.OpenedFolders);
        Assert.True(Directory.Exists(_services.BackupsFolder));
    }

    [Fact]
    public void Settings_screen_shows_the_version()
    {
        Assert.Equal("Dokkan Pulse 2.0.3", SettingsViewModel.VersionText);
        Assert.Equal(new Version(2, 0, 3, 0), typeof(SettingsViewModel).Assembly.GetName().Version);
    }

    [Fact]
    public void A_patches_db_given_on_the_command_line_is_not_saved()
    {
        var settingsFile = _tmp.Combine("sandbox", "settings.json");
        var saved = File.ReadAllText(settingsFile);
        var other = _tmp.Combine("other.sqlite");
        File.Copy(_patchCopy, other);

        var settings = Settings();
        _dialogs.NextPick = other;
        settings.OpenPatchDbCommand.Execute(null);

        Assert.Equal(other, _services.PatchDbPath);
        Assert.Equal(other, settings.PatchDbPath);
        Assert.Equal(saved, File.ReadAllText(settingsFile));
    }

    [Fact]
    public void Codes_folder_round_trips_and_a_bad_one_shows_the_error_bar()
    {
        var settingsFile = _tmp.Combine("sandbox", "settings.json");
        Assert.Contains(_codes.Replace("\\", "\\\\"), File.ReadAllText(settingsFile));   // outside the app folder: absolute
        Assert.Equal(_codes, Start().CodesFolder);

        var main = new MainViewModel(_services, _dialogs);
        var settings = Settings(main);
        var empty = _tmp.Combine("no codes here");
        Directory.CreateDirectory(empty);
        _dialogs.NextPick = empty;
        settings.ChooseCodesFolderCommand.Execute(null);

        Assert.Equal(empty, _services.CodesFolder);
        Assert.True(main.HasProblems);
        Assert.Contains(main.Problems, p => p.StartsWith("Codes:"));
        Assert.True(settings.MessageIsError);

        _dialogs.NextPick = _codes;                            // back to a good one
        settings.ChooseCodesFolderCommand.Execute(null);
        Assert.False(main.HasProblems);
        Assert.Equal("Saved and reloaded.", settings.Message);
    }

    [Fact]
    public void Back_from_settings_returns_to_the_mod_unless_something_was_reloaded()
    {
        var main = new MainViewModel(_services, _dialogs);
        var editor = NewModEditor("Back Test");
        main.CurrentPage = editor;

        var settings = Settings(main);
        settings.BackCommand.Execute(null);
        Assert.Same(editor, main.CurrentPage);

        settings = Settings(main);
        settings.BackupCountText = "7";
        settings.SaveBackupCountCommand.Execute(null);          // reloads the DB
        settings.BackCommand.Execute(null);
        Assert.IsType<ModsListViewModel>(main.CurrentPage);
    }
}
