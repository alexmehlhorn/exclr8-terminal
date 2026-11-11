using System.Linq;
using Exclr8.Terminal.Buffer;
using Xunit;
using static Exclr8.Terminal.Tests.TestHelpers;

namespace Exclr8.Terminal.Tests;

/// <summary>
/// Scrollback rows are stored trimmed to their last non-pristine cell
/// (memory: limit × cols × 24 bytes otherwise). These pin that the trim
/// is lossless for everything a user can observe — text, attributes,
/// selection, search, reflow — and that short rows never index past
/// their end.
/// </summary>
public class ScrollbackTrimTests
{
    private static TerminalBuffer Buf(int cols = 40, int rows = 3)
    {
        var b = new TerminalBuffer(cols, rows);
        b.ScrollbackLimit = 100;
        return b;
    }

    private static string Text(TerminalCell[] row)
        => new string(row.Select(c => c.Rune == 0 ? ' ' : (char)c.Rune).ToArray());

    [Fact]
    public void ShortLine_IsStoredAtContentWidth_NotWindowWidth()
    {
        var buf = Buf();
        buf.Feed("hello\r\n\r\n\r\n\r\n");          // push "hello" into history
        Assert.True(buf.ScrollbackCount >= 1);
        buf.SetScrollOffset(buf.ScrollbackCount);
        var row = buf.GetRowForRender(0)!;
        Assert.Equal(5, row.Length);
        Assert.Equal("hello", Text(row));
    }

    [Fact]
    public void BackgroundOnlyCells_AreContent_AndSurviveTheTrim()
    {
        var buf = Buf();
        // "ab" then erase-to-end-of-line with a red background (BCE).
        buf.Feed("ab\x1b[41m\x1b[K\x1b[0m\r\n\r\n\r\n\r\n");
        buf.SetScrollOffset(buf.ScrollbackCount);
        var row = buf.GetRowForRender(0)!;
        Assert.Equal(40, row.Length);                 // coloured padding kept in full
        Assert.True(row[39].BgIndex != 0 || row[39].BgRgb != 0 || row[39].Flags != 0);
    }

    [Fact]
    public void FullWidthLine_IsStoredWhole()
    {
        var buf = Buf(cols: 10);
        buf.Feed("0123456789\r\n\r\n\r\n\r\n");
        buf.SetScrollOffset(buf.ScrollbackCount);
        Assert.Equal("0123456789", Text(buf.GetRowForRender(0)!));
    }

    [Fact]
    public void SelectionAcrossTrimmedRows_CopiesExactText()
    {
        var buf = Buf();
        buf.Feed("first\r\nsecond line\r\nthird\r\n\r\n\r\n\r\n");
        buf.SelectAll();
        var lines = buf.GetSelectedText().Split('\n').Select(l => l.TrimEnd()).ToArray();
        Assert.Equal("first", lines[0]);
        Assert.Equal("second line", lines[1]);
        Assert.Equal("third", lines[2]);
    }

    [Fact]
    public void SelectWord_PastTheEndOfATrimmedRow_DoesNotThrow()
    {
        var buf = Buf();
        buf.Feed("word\r\n\r\n\r\n\r\n");
        buf.SetScrollOffset(buf.ScrollbackCount);
        buf.SelectWord(0, 30);                         // far right of a 4-cell row
        Assert.NotNull(buf.Selection);
        buf.SelectWord(0, 2);                          // inside the word
        var (_, c1, _, c2) = buf.Selection!.Normalized();
        Assert.Equal((0, 3), (c1, c2));
    }

    [Fact]
    public void Search_FindsTextInTrimmedHistory()
    {
        var buf = Buf();
        buf.Feed("needle here\r\n\r\n\r\n\r\n\r\n");
        buf.Search("needle");
        Assert.Single(buf.SearchMatches);
    }

    [Fact]
    public void Reflow_AfterTrim_KeepsHistoryText()
    {
        var buf = Buf(cols: 40);
        buf.Feed("alpha beta gamma\r\nshort\r\n\r\n\r\n\r\n\r\n");
        buf.Resize(8, 3);                              // narrower: lines re-wrap
        buf.Resize(40, 3);                             // and back
        buf.SelectAll();
        var text = buf.GetSelectedText();
        Assert.Contains("alpha beta gamma", text);
        Assert.Contains("short", text);
    }

    [Fact]
    public void SteadyStateScroll_KeepsWorkingPastTheRingLimit()
    {
        var buf = new TerminalBuffer(20, 3);
        buf.ScrollbackLimit = 10;
        for (int i = 0; i < 200; i++) buf.Feed($"line {i}\r\n");
        Assert.Equal(10, buf.ScrollbackCount);
        buf.SetScrollOffset(buf.ScrollbackCount);
        // Oldest retained history row is intact and right-sized.
        var oldest = buf.GetRowForRender(0)!;
        Assert.StartsWith("line ", Text(oldest));
        Assert.True(oldest.Length < 20);
        // Live screen rows are still full width (recycled, not trimmed).
        buf.SetScrollOffset(0);
        Assert.Equal(20, buf.GetRowForRender(0)!.Length);
    }
}
