using System.Text;
using SysBot.Base;

namespace SysBot.Pokemon.WinForms;

/// <summary>
/// Forward logs to a TextBox with optional per-game filtering.
/// </summary>
public sealed class TextBoxForwarder(TextBoxBase Box, Func<string, ProgramMode?>? resolveMode = null) : ILogForwarder
{
    private const int MaxBufferedEntries = 500;

    /// <summary>
    /// Synchronize access to the buffer and TextBox. Only the GUI thread should be writing to the TextBox.
    /// </summary>
    private readonly Lock _logLock = new();
    private readonly List<(ProgramMode? Mode, string Line)> _buffer = [];
    private ProgramMode? _filterMode;

    public void SetFilter(ProgramMode? mode)
    {
        string content;
        lock (_logLock)
        {
            _filterMode = mode;
            content = BuildFilteredText();
        }

        if (Box.InvokeRequired)
            Box.BeginInvoke((MethodInvoker)(() => ReplaceLog(content)));
        else
            ReplaceLog(content);
    }

    public void Forward(string message, string identity)
    {
        var mode = resolveMode?.Invoke(identity);
        var prefix = mode is { } m ? $"[{m}] " : "- ";
        var line = $"[{DateTime.Now:HH:mm:ss}] {prefix}{identity}: {message}{Environment.NewLine}";

        bool shouldDisplay;
        lock (_logLock)
        {
            _buffer.Add((mode, line));
            if (_buffer.Count > MaxBufferedEntries)
                _buffer.RemoveRange(0, _buffer.Count / 4);

            shouldDisplay = _filterMode is null || _filterMode == mode;
        }

        if (!shouldDisplay)
            return;

        if (Box.InvokeRequired)
            Box.BeginInvoke((MethodInvoker)(() => UpdateLog(line)));
        else
            UpdateLog(line);
    }

    private string BuildFilteredText()
    {
        var sb = new StringBuilder();
        var max = Box.MaxLength > 0 ? Box.MaxLength - 256 : int.MaxValue;
        for (int i = _buffer.Count - 1; i >= 0; i--)
        {
            var entry = _buffer[i];
            if (_filterMode is not null && entry.Mode != _filterMode)
                continue;
            if (sb.Length + entry.Line.Length > max)
                break;
            sb.Insert(0, entry.Line);
        }
        return sb.ToString();
    }

    private void ReplaceLog(string content)
    {
        Box.Text = content;
        Box.SelectionStart = Box.TextLength;
        Box.ScrollToCaret();
    }

    private void UpdateLog(string line)
    {
        // If we exceed the MaxLength, remove the top 1/4 of the lines.
        // Don't change .Text directly; truncating to the middle of a line distorts the log formatting.
        var text = Box.Text;
        var max = Box.MaxLength;
        if (text.Length + line.Length + 2 >= max)
        {
            var lines = Box.Lines;
            Box.Lines = lines[(lines.Length / 4)..];
            Box.Refresh();
        }

        Box.AppendText(line);
    }
}
