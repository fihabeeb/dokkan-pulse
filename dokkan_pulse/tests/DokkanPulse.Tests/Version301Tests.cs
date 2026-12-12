using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DokkanPulse.App.Controls;
using DokkanPulse.App.Views;
using DokkanPulse.Core;
using Microsoft.Data.Sqlite;

namespace DokkanPulse.Tests;

/// <summary>3.0.1 – passive text formatting: ★ Line and Auto format (Core logic, then the bar on a real text box).</summary>
public sealed class Version301Tests : IDisposable
{
    private readonly TempFolder _tmp = new();

    public void Dispose() => _tmp.Dispose();

    private const string Text3 = "Ki +3\r\nATK +50%\r\nDEF +20%";

    // ------------------------------------------------------------------ ★ Line

    [Theory]
    [InlineData(0, "*Ki +3*\r\nATK +50%\r\nDEF +20%", 0)]          // first line, caret at its start stays before the star
    [InlineData(2, "*Ki +3*\r\nATK +50%\r\nDEF +20%", 3)]          // caret moves with its character
    [InlineData(5, "*Ki +3*\r\nATK +50%\r\nDEF +20%", 6)]          // at the line's end: before the closing star
    [InlineData(10, "Ki +3\r\n*ATK +50%*\r\nDEF +20%", 11)]        // middle line
    [InlineData(25, "Ki +3\r\nATK +50%\r\n*DEF +20%*", 26)]        // last line, caret at the very end
    public void Star_wraps_the_caret_line_and_keeps_crlf(int caret, string expected, int expectedCaret)
    {
        var (text, newCaret) = PassiveTextFormat.ToggleStarLine(Text3, caret);
        Assert.Equal(expected, text);
        Assert.Equal(expectedCaret, newCaret);
        Assert.Equal(2, text.Split("\r\n").Length - 1);
    }

    [Fact]
    public void Star_again_removes_them_and_the_caret_stays_on_the_line()
    {
        var (wrapped, c1) = PassiveTextFormat.ToggleStarLine(Text3, 10);
        var (back, c2) = PassiveTextFormat.ToggleStarLine(wrapped, c1);
        Assert.Equal(Text3, back);
        Assert.Equal(10, c2);
        Assert.Equal(("Ki +3\r\nATK +50%", 7), PassiveTextFormat.ToggleStarLine("Ki +3\r\n*ATK +50%*", 7));   // caret before the star
        Assert.Equal(("ATK", 3), PassiveTextFormat.ToggleStarLine("*ATK*", 5));
        // Only a line that starts AND ends with * is unwrapped.
        Assert.Equal("**ATK +50%*", PassiveTextFormat.ToggleStarLine("*ATK +50%", 1).Text);
        Assert.Equal("*ATK*", PassiveTextFormat.ToggleStarLine("ATK", 0).Text);
    }

    [Fact]
    public void Star_leaves_an_empty_or_blank_line_alone()
    {
        const string text = "a\r\n\r\n   \r\nb";
        Assert.Equal((text, 3), PassiveTextFormat.ToggleStarLine(text, 3));
        Assert.Equal((text, 6), PassiveTextFormat.ToggleStarLine(text, 6));
        Assert.Equal(("", 0), PassiveTextFormat.ToggleStarLine("", 0));
        Assert.Equal("a\n*b*\nc", PassiveTextFormat.ToggleStarLine("a\nb\nc", 2).Text);      // \n-only text works too
    }

    // ------------------------------------------------------------------ Auto format

    [Fact]
    public void Auto_format_replaces_once_and_perm_and_adds_up_g()
    {
        var r = PassiveTextFormat.AutoFormat("!1 ATK +50%\r\nperm DEF +20% & Ki +2!1");
        Assert.Equal("{passiveImg:once} ATK +50%{passiveImg:up_g}\r\n{passiveImg:forever} DEF +20%{passiveImg:up_g} & Ki +2{passiveImg:once}", r.Text);
        Assert.Equal((2, 1, 2), (r.Once, r.Forever, r.UpG));
        Assert.Equal("2 once, 1 forever, 2 up_g", r.Summary);
    }

    [Theory]
    [InlineData("permanent ATK", "permanent ATK")]
    [InlineData("ATK (perm)", "ATK ({passiveImg:forever})")]
    [InlineData("Perm ATK", "Perm ATK")]                                              // case-sensitive
    [InlineData("superperm perm_x perms", "superperm perm_x perms")]
    [InlineData("{passiveImg:forever} perm", "{passiveImg:forever} {passiveImg:forever}")]
    [InlineData("{passiveImg:perm}", "{passiveImg:perm}")]                           // never inside a tag
    [InlineData("perm\r\nperm", "{passiveImg:forever}\r\n{passiveImg:forever}")]
    public void Perm_only_as_a_whole_word_outside_tags(string text, string expected) =>
        Assert.Equal(expected, PassiveTextFormat.AutoFormat(text).Text);

    [Fact]
    public void Percent_gets_up_g_unless_it_already_has_it()
    {
        Assert.Equal("50%{passiveImg:up_g}", PassiveTextFormat.AutoFormat("50%").Text);
        var already = PassiveTextFormat.AutoFormat("50%{passiveImg:up_g} and 20%");
        Assert.Equal("50%{passiveImg:up_g} and 20%{passiveImg:up_g}", already.Text);
        Assert.Equal(1, already.UpG);
        Assert.Equal("%{passiveImg:up_g}%{passiveImg:up_g}", PassiveTextFormat.AutoFormat("%%").Text);
        Assert.Equal("50%{passiveImg:up_g} {passiveImg:up_g}", PassiveTextFormat.AutoFormat("50% {passiveImg:up_g}").Text);   // not directly after
    }

    [Fact]
    public void Twice_changes_nothing_the_second_time_and_nothing_else_changes()
    {
        const string text = "  !1 perm ATK +50%\r\n\r\n\tDEF +20% (permanent)  \n end ";
        var first = PassiveTextFormat.AutoFormat(text);
        var second = PassiveTextFormat.AutoFormat(first.Text);
        Assert.Equal(first.Text, second.Text);
        Assert.False(second.Changed);
        Assert.Equal("Nothing to format", second.Summary);
        Assert.Equal("  {passiveImg:once} {passiveImg:forever} ATK +50%{passiveImg:up_g}\r\n\r\n\tDEF +20%{passiveImg:up_g} (permanent)  \n end ", first.Text);
        Assert.Equal(("", false), (PassiveTextFormat.AutoFormat("").Text, PassiveTextFormat.AutoFormat("").Changed));
    }

    [Fact]
    public void Real_descriptions_round_trip_with_only_the_expected_changes()
    {
        var path = TestFiles.CopyOfPatchDb(_tmp);
        using var conn = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT itemized_description FROM passive_skill_sets WHERE itemized_description LIKE '%\\%%' ESCAPE '\\' ORDER BY id DESC LIMIT 200";
        var texts = new List<string>();
        using (var r = cmd.ExecuteReader())
            while (r.Read()) if (!r.IsDBNull(0)) texts.Add(r.GetString(0));
        Assert.NotEmpty(texts);
        Assert.Contains(texts, t => t.Contains("\r\n", StringComparison.Ordinal) || t.Contains('\n'));

        foreach (var text in texts)
        {
            var result = PassiveTextFormat.AutoFormat(text);
            Assert.Equal((result.Once, result.Forever, result.UpG), OnlyExpectedChanges(text, result.Text));
            Assert.Equal(text.Count(c => c == '\n'), result.Text.Count(c => c == '\n'));
            Assert.Equal(text.Count(c => c == '\r'), result.Text.Count(c => c == '\r'));
            Assert.False(PassiveTextFormat.AutoFormat(result.Text).Changed);
        }
    }

    /// <summary>Walks both texts: every difference must be one of the three edits. Returns how many of each.</summary>
    private static (int Once, int Forever, int UpG) OnlyExpectedChanges(string before, string after)
    {
        int i = 0, j = 0, once = 0, forever = 0, upG = 0;
        bool At(string s, int k, string what) => string.CompareOrdinal(s, k, what, 0, what.Length) == 0;
        bool Word(int k) => k >= 0 && k < before.Length && (char.IsLetterOrDigit(before[k]) || before[k] == '_');
        while (i < before.Length)
        {
            if (At(before, i, "!1") && At(after, j, PassiveTextFormat.Once)) { i += 2; j += PassiveTextFormat.Once.Length; once++; continue; }
            if (At(before, i, "perm") && !Word(i - 1) && !Word(i + 4) && At(after, j, PassiveTextFormat.Forever))
            { i += 4; j += PassiveTextFormat.Forever.Length; forever++; continue; }
            Assert.True(j < after.Length && before[i] == after[j], $"Unexpected change at {i} in: {before}");
            i++; j++;
            if (before[i - 1] == '%' && !At(before, i, PassiveTextFormat.UpG))
            {
                Assert.True(At(after, j, PassiveTextFormat.UpG), $"No up_g after % at {i - 1} in: {before}");
                j += PassiveTextFormat.UpG.Length;
                upG++;
            }
        }
        Assert.Equal(after.Length, j);
        return (once, forever, upG);
    }

    // ------------------------------------------------------------------ the bar on a text box

    private static void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Xunit.Sdk.XunitException("UI test failed: " + failure);
    }

    [Fact]
    public void The_bar_edits_the_box_undoably_and_keeps_crlf()
    {
        OnUiThread(() =>
        {
            var box = new TextBox { AcceptsReturn = true, Text = "!1 Ki +3\r\nATK +50%\r\nperm DEF" };
            var bar = new PassiveFormatBar { Target = box };
            var window = new Window
            {
                Content = new StackPanel { Children = { bar, box } }, Left = -10000, Top = -10000, Width = 600, Height = 300,
                ShowActivated = false, ShowInTaskbar = false,
            };
            window.Show();
            box.CaretIndex = 12;                                                             // in "ATK +50%"

            bar.ToggleStar();
            Assert.Equal("!1 Ki +3\r\n*ATK +50%*\r\nperm DEF", box.Text);
            Assert.Equal(13, box.CaretIndex);
            bar.AutoFormat();
            Assert.Equal("{passiveImg:once} Ki +3\r\n*ATK +50%{passiveImg:up_g}*\r\n{passiveImg:forever} DEF", box.Text);
            Assert.Equal("1 once, 1 forever, 1 up_g", bar.Message);

            // Ctrl+Z undoes each step like any other edit.
            Assert.True(box.CanUndo);
            box.Undo();
            Assert.Equal("!1 Ki +3\r\n*ATK +50%*\r\nperm DEF", box.Text);
            box.Undo();
            Assert.Equal("!1 Ki +3\r\nATK +50%\r\nperm DEF", box.Text);

            bar.AutoFormat();
            bar.AutoFormat();
            Assert.Equal("Nothing to format", bar.Message);
            box.Undo();                                                                      // the second press made no step
            Assert.Equal("!1 Ki +3\r\nATK +50%\r\nperm DEF", box.Text);

            box.IsReadOnly = true;
            bar.ToggleStar();
            Assert.Equal("!1 Ki +3\r\nATK +50%\r\nperm DEF", box.Text);
            window.Close();
        });
    }

    [Fact]
    public void The_shortcuts_are_ctrl_shift_8_and_ctrl_shift_f()
    {
        Assert.Equal((Key.D8, ModifierKeys.Control | ModifierKeys.Shift), (PassiveFormatBar.StarGesture.Key, PassiveFormatBar.StarGesture.Modifiers));
        Assert.Equal((Key.F, ModifierKeys.Control | ModifierKeys.Shift), (PassiveFormatBar.AutoFormatGesture.Key, PassiveFormatBar.AutoFormatGesture.Modifiers));
    }

    [Fact]
    public void Only_the_passive_description_editor_shows_the_tools_and_ok_or_cancel_work_as_before()
    {
        OnUiThread(() =>
        {
            var passive = new TextEditorWindow("In-game description", "ATK +50%", TextFormatting.Passive);
            Assert.Equal(Visibility.Visible, passive.FormatBar.Visibility);
            Assert.Same(passive.Editor, passive.FormatBar.Target);
            Assert.Contains("Ctrl+Shift+F", passive.Hint.Text);
            var other = new TextEditorWindow("SA description", "ATK +50%");
            Assert.Equal(Visibility.Collapsed, other.FormatBar.Visibility);

            passive.WindowState = WindowState.Normal;
            passive.Left = passive.Top = -10000;
            passive.ShowActivated = false;
            passive.Show();
            passive.FormatBar.AutoFormat();
            Assert.Equal("ATK +50%{passiveImg:up_g}", passive.Text);
            passive.Accept();
            Assert.Equal("ATK +50%{passiveImg:up_g}", passive.Result);

            var cancelled = new TextEditorWindow("In-game description", "ATK +50%", TextFormatting.Passive)
                { WindowState = WindowState.Normal, Left = -10000, Top = -10000, ShowActivated = false };
            cancelled.Show();
            cancelled.FormatBar.ToggleStar();
            cancelled.Cancel();
            Assert.Null(cancelled.Result);
        });
    }
}
