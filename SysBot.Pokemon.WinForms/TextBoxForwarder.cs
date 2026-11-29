using System.Text;
using SysBot.Base;

namespace SysBot.Pokemon.WinForms;

/// <summary>
/// Forward logs to a TextBox with optional per-profile filtering.
/// </summary>
public sealed class TextBoxForwarder(TextBoxBase Box, Func<string, string?>? resolveTag = null) : ILogForwarder
{
    private const int MaxBufferedEntries = 500;

    /// <summary>
    /// Synchronize access to the buffer and TextBox. Only the GUI thread should be writing to the TextBox.
    /// </summary>
    private readonly Lock _logLock = new();
    private readonly List<(string? Tag, string Line)> _buffer = [];
    private string? _filterTag;

    public void SetFilter(string? tag)
    {
        string content;
        lock (_logLock)
        {
            _filterTag = string.IsNullOrWhiteSpace(tag) ? null : tag;
            content = BuildFilteredText();
        }

        if (Box.InvokeRequired)
            Box.BeginInvoke((MethodInvoker)(() => ReplaceLog(content)));
        else
            ReplaceLog(content);
    }

    public void RenameTag(string oldTag, string newTag)
    {
        string? refreshed = null;
        lock (_logLock)
        {
            for (int i = 0; i < _buffer.Count; i++)
            {
                if (string.Equals(_buffer[i].Tag, oldTag, StringComparison.OrdinalIgnoreCase))
                    _buffer[i] = (newTag, _buffer[i].Line);
            }

            if (string.Equals(_filterTag, oldTag, StringComparison.OrdinalIgnoreCase))
            {
                _filterTag = newTag;
                refreshed = BuildFilteredText();
            }
        }

        if (refreshed is null)
            return;

        if (Box.InvokeRequired)
            Box.BeginInvoke((MethodInvoker)(() => ReplaceLog(refreshed)));
        else
            ReplaceLog(refreshed);
    }

    public void Forward(string message, string identity)
    {
        var tag = resolveTag?.Invoke(identity);
        var prefix = !string.IsNullOrWhiteSpace(tag) ? $"[{tag}] " : "- ";
        var line = $"[{DateTime.Now:HH:mm:ss}] {prefix}{identity}: {message}{Environment.NewLine}";

        bool shouldDisplay;
        lock (_logLock)
        {
            _buffer.Add((tag, line));
            if (_buffer.Count > MaxBufferedEntries)
                _buffer.RemoveRange(0, _buffer.Count / 4);

            shouldDisplay = _filterTag is null || string.Equals(_filterTag, tag, StringComparison.OrdinalIgnoreCase);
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
            if (_filterTag is not null && !string.Equals(_filterTag, entry.Tag, StringComparison.OrdinalIgnoreCase))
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
