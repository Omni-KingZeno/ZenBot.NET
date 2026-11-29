namespace SysBot.Pokemon.WinForms;

internal static class ProfileDialog
{
    public const int MaxProfileNameLength = 16;

    private static readonly char[] InvalidNameChars = [.. Path.GetInvalidFileNameChars(), '[', ']'];

    public static (string Profile, GameMode Mode)? ShowCreateProfile(
        IWin32Window owner,
        GameMode defaultMode,
        IEnumerable<string> existingProfiles)
    {
        var existing = new HashSet<string>(existingProfiles, StringComparer.OrdinalIgnoreCase);

        string SuggestName(GameMode mode)
        {
            var baseName = mode.ToString();
            for (int i = 2; i < 100; i++)
            {
                var candidate = $"{baseName}-{i}";
                if (!existing.Contains(candidate))
                    return candidate;
            }
            return $"{baseName}-Alt";
        }

        using var form = CreateBaseDialog("New Profile");
        var layout = CreateLayout(form, rowCount: 3);

        var lblGame = CreateLabel(form, "Game:");
        var cbGame = new ComboBox
        {
            Width = form.LogicalToDeviceUnits(210),
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = ScalePadding(form, 0, 4, 0, 4),
            DropDownStyle = ComboBoxStyle.DropDownList,
        };
        foreach (var m in Enum.GetValues<GameMode>())
            cbGame.Items.Add(m);
        cbGame.SelectedItem = defaultMode;

        var lblName = CreateLabel(form, "Profile Name:");
        var tbName = new TextBox
        {
            Width = form.LogicalToDeviceUnits(210),
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = ScalePadding(form, 0, 4, 0, 4),
            MaxLength = MaxProfileNameLength,
            Text = SuggestName(defaultMode),
        };

        var userEdited = false;
        tbName.TextChanged += (_, _) => userEdited = true;
        cbGame.SelectedIndexChanged += (_, _) =>
        {
            if (!userEdited && cbGame.SelectedItem is GameMode m)
            {
                var prev = userEdited;
                tbName.Text = SuggestName(m);
                userEdited = prev;
            }
        };

        var (buttons, btnOk, btnCancel) = CreateButtonRow(form, "Create");

        (string Profile, GameMode Mode)? result = null;
        btnOk.Click += (_, _) =>
        {
            var name = tbName.Text.Trim();
            if (!ValidateProfileName(name, out var error))
            {
                WinFormsUtil.Alert(error);
                return;
            }
            if (existing.Contains(name))
            {
                WinFormsUtil.Alert($"A profile named '{name}' already exists.");
                return;
            }

            result = (name, (GameMode)cbGame.SelectedItem!);
            form.DialogResult = DialogResult.OK;
            form.Close();
        };

        layout.Controls.Add(lblGame, 0, 0);
        layout.Controls.Add(cbGame, 1, 0);
        layout.Controls.Add(lblName, 0, 1);
        layout.Controls.Add(tbName, 1, 1);
        layout.Controls.Add(buttons, 0, 2);
        layout.SetColumnSpan(buttons, 2);

        form.Controls.Add(layout);
        form.AcceptButton = btnOk;
        form.CancelButton = btnCancel;
        form.Shown += (_, _) =>
        {
            tbName.Focus();
            tbName.SelectAll();
        };

        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }

    public static string? ShowChangeProfile(
        IWin32Window owner,
        GameMode mode,
        string currentProfile,
        IEnumerable<string> sameModeProfiles,
        Func<string, GameMode?> resolveExistingMode)
    {
        using var form = CreateBaseDialog($"Change Profile ({mode})");
        var layout = CreateLayout(form, rowCount: 2);

        var lbl = CreateLabel(form, "Profile:");
        var cb = new ComboBox
        {
            Width = form.LogicalToDeviceUnits(210),
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = ScalePadding(form, 0, 4, 0, 4),
            MaxLength = MaxProfileNameLength,
            DropDownStyle = ComboBoxStyle.DropDown,
        };
        foreach (var p in sameModeProfiles)
            cb.Items.Add(p);
        cb.Text = currentProfile;

        var (buttons, btnOk, btnCancel) = CreateButtonRow(form, "Apply");

        string? result = null;
        btnOk.Click += (_, _) =>
        {
            var name = cb.Text.Trim();
            if (!ValidateProfileName(name, out var error))
            {
                WinFormsUtil.Alert(error);
                return;
            }
            if (resolveExistingMode(name) is { } existingMode && existingMode != mode)
            {
                WinFormsUtil.Alert($"Profile '{name}' belongs to {existingMode}. Choose a different name for {mode}.");
                return;
            }

            result = name;
            form.DialogResult = DialogResult.OK;
            form.Close();
        };

        layout.Controls.Add(lbl, 0, 0);
        layout.Controls.Add(cb, 1, 0);
        layout.Controls.Add(buttons, 0, 1);
        layout.SetColumnSpan(buttons, 2);

        form.Controls.Add(layout);
        form.AcceptButton = btnOk;
        form.CancelButton = btnCancel;

        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }

    public static string? ShowRenameProfile(
        IWin32Window owner,
        string currentProfile,
        IEnumerable<string> existingProfiles)
    {
        var existing = new HashSet<string>(existingProfiles, StringComparer.OrdinalIgnoreCase);
        using var form = CreateBaseDialog($"Rename Profile ({currentProfile})");
        var layout = CreateLayout(form, rowCount: 2);

        var lbl = CreateLabel(form, "New Name:");
        var tb = new TextBox
        {
            Width = form.LogicalToDeviceUnits(210),
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = ScalePadding(form, 0, 4, 0, 4),
            MaxLength = MaxProfileNameLength,
            Text = currentProfile,
        };

        var (buttons, btnOk, btnCancel) = CreateButtonRow(form, "Rename");

        string? result = null;
        btnOk.Click += (_, _) =>
        {
            var name = tb.Text.Trim();
            if (!ValidateProfileName(name, out var error))
            {
                WinFormsUtil.Alert(error);
                return;
            }
            if (!name.Equals(currentProfile, StringComparison.OrdinalIgnoreCase) && existing.Contains(name))
            {
                WinFormsUtil.Alert($"A profile named '{name}' already exists.");
                return;
            }

            result = name;
            form.DialogResult = DialogResult.OK;
            form.Close();
        };

        layout.Controls.Add(lbl, 0, 0);
        layout.Controls.Add(tb, 1, 0);
        layout.Controls.Add(buttons, 0, 1);
        layout.SetColumnSpan(buttons, 2);

        form.Controls.Add(layout);
        form.AcceptButton = btnOk;
        form.CancelButton = btnCancel;
        form.Shown += (_, _) =>
        {
            tb.Focus();
            tb.SelectAll();
        };

        return form.ShowDialog(owner) == DialogResult.OK ? result : null;
    }

    private static Form CreateBaseDialog(string title) => new()
    {
        Text = title,
        FormBorderStyle = FormBorderStyle.FixedDialog,
        StartPosition = FormStartPosition.CenterParent,
        MaximizeBox = false,
        MinimizeBox = false,
        ShowInTaskbar = false,
        AutoScaleMode = AutoScaleMode.None,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
    };

    private static TableLayoutPanel CreateLayout(Form form, int rowCount)
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = rowCount,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = ScalePadding(form, 14, 12, 14, 12),
            Margin = Padding.Empty,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < rowCount; i++)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        return layout;
    }

    private static Label CreateLabel(Form form, string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = ScalePadding(form, 0, 4, 10, 4),
    };

    private static (FlowLayoutPanel Panel, Button OkButton, Button CancelButton) CreateButtonRow(Form form, string okText)
    {
        var minBtnSize = form.LogicalToDeviceUnits(new Size(80, 26));
        var btnPadding = ScalePadding(form, 8, 2, 8, 2);

        var btnOk = new Button
        {
            Text = okText,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = minBtnSize,
            Padding = btnPadding,
            Margin = new Padding(0, 0, form.LogicalToDeviceUnits(8), 0),
            DialogResult = DialogResult.None,
        };

        var btnCancel = new Button
        {
            Text = "Cancel",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = minBtnSize,
            Padding = btnPadding,
            Margin = Padding.Empty,
            DialogResult = DialogResult.Cancel,
        };

        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Right,
            Margin = ScalePadding(form, 0, 10, 0, 0),
            Padding = Padding.Empty,
        };
        panel.Controls.Add(btnOk);
        panel.Controls.Add(btnCancel);

        return (panel, btnOk, btnCancel);
    }

    private static bool ValidateProfileName(string name, out string error)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            error = "Please enter a profile name.";
            return false;
        }
        if (name.Length > MaxProfileNameLength)
        {
            error = $"Profile name must be {MaxProfileNameLength} characters or fewer.";
            return false;
        }
        if (name.IndexOfAny(InvalidNameChars) >= 0)
        {
            error = "Profile name cannot contain brackets ([ ]) or invalid filename characters.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static Padding ScalePadding(Form form, int left, int top, int right, int bottom) => new(
        form.LogicalToDeviceUnits(left),
        form.LogicalToDeviceUnits(top),
        form.LogicalToDeviceUnits(right),
        form.LogicalToDeviceUnits(bottom));
}

