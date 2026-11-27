using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

class MainForm : Form
{
    static readonly Color Good = Color.FromArgb(0, 128, 0), Bad = Color.FromArgb(192, 0, 0), Warn = Color.FromArgb(176, 96, 0);
    const string ImageFilter = "Images|*.png;*.jpg;*.jpeg;*.tga;*.bmp;*.tif;*.tiff|All files|*.*";

    readonly TableLayoutPanel grid = new() { ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 4) };
    readonly TextBox fbx, name, output, game, diffuse, normal, specular;
    readonly Label gameWarning = new() { AutoSize = true, ForeColor = Warn, Visible = false, Margin = new Padding(3, 0, 3, 4), Text = @"Bannerlord not found here (Modules\Native\AssetPackages\materials.tpac is missing)." };
    readonly ComboBox maxSize = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
    readonly CheckBox compressOut = new() { Text = "Compress (lossless)", Checked = true, AutoSize = true, Margin = new Padding(16, 5, 3, 3) };
    readonly CheckBox flipGreen = new() { Text = "Flip normal green (OpenGL maps)", AutoSize = true, Margin = new Padding(16, 5, 3, 3) };
    readonly NumericUpDown scale = new() { DecimalPlaces = 3, Minimum = 0.001m, Maximum = 10000, Increment = 0.1m, Value = 1, Width = 80 };
    readonly Button import = new() { Text = "Import", AutoSize = true, MinimumSize = new Size(120, 32), Margin = new Padding(0, 3, 8, 3) };
    readonly Button compress = new() { Text = "Compress .tpac...", AutoSize = true, MinimumSize = new Size(0, 32), Margin = new Padding(0, 3, 8, 3) };
    readonly CheckBox stripEdit = new() { Text = "+ remove editor mesh data (smaller, test in game)", AutoSize = true, Margin = new Padding(0, 9, 8, 3) };
    readonly Button openOut = new() { Text = "Open output folder", AutoSize = true, MinimumSize = new Size(0, 32), Enabled = false };
    readonly Label status = new() { Dock = DockStyle.Fill, AutoSize = false, Height = 22, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 4, 0, 4) };
    readonly TextBox log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Dock = DockStyle.Fill, BackColor = SystemColors.Window, Font = new Font("Consolas", 9f), Margin = new Padding(0) };

    // the name and output folder follow the FBX until the user types their own
    bool nameIsDefault = true, outIsDefault = true, settingDefaults;
    string lastOut;

    public MainForm(string fbxPath)
    {
        Text = "TpacImporter 0.3";
        Font = new Font("Segoe UI", 9f);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(720, 620);
        ClientSize = new Size(760, 640);
        StartPosition = FormStartPosition.CenterScreen;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(12) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var pick = new ContextMenuStrip();
        pick.Items.Add("FBX file...", null, (_, _) => PickFile(fbx, "FBX model|*.fbx|All files|*.*"));
        pick.Items.Add("Folder (convert every FBX in it)...", null, (_, _) => PickFolder(fbx));
        fbx = Row("FBX file or folder", null);
        var pickBtn = new Button { Text = "Browse...", AutoSize = true, Anchor = AnchorStyles.Left };
        pickBtn.Click += (_, _) => pick.Show(pickBtn, new Point(0, pickBtn.Height));
        grid.SetColumnSpan(fbx, 1); grid.Controls.Add(pickBtn, 2, grid.RowCount - 1);
        name = Row("Asset name", null);
        output = Row("Output module folder", () => PickFolder(output));
        game = Row("Game folder", () => PickFolder(game));
        Span(gameWarning, 1, 2);
        Span(new Label { Text = "Texture overrides (optional): leave empty to use the textures linked in the FBX.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 10, 3, 4) }, 0, 3);
        diffuse = Row("Diffuse", () => PickFile(diffuse, ImageFilter));
        normal = Row("Normal", () => PickFile(normal, ImageFilter));
        specular = Row("Specular", () => PickFile(specular, ImageFilter));

        maxSize.Items.AddRange(new object[] { 512, 1024, 2048, 4096 });
        maxSize.SelectedItem = 2048;
        var opts = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        opts.Controls.Add(maxSize);
        opts.Controls.Add(flipGreen);
        opts.Controls.Add(compressOut);
        opts.Controls.Add(new Label { Text = "Scale", AutoSize = true, Margin = new Padding(16, 6, 3, 3) });
        opts.Controls.Add(scale);
        // adding at row == RowCount grows RowCount, so take the row index once for both cells
        int optRow = grid.RowCount++;
        grid.Controls.Add(new Label { Text = "Max texture size", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 0) }, 0, optRow);
        grid.Controls.Add(opts, 1, optRow); grid.SetColumnSpan(opts, 2);

        var actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 0) };
        actions.Controls.Add(import);
        actions.Controls.Add(compress);
        actions.Controls.Add(stripEdit);
        actions.Controls.Add(openOut);

        Add(root, new Label { Text = "FBX + textures to a Bannerlord .tpac, no Modding Kit needed.", AutoSize = true, Margin = new Padding(0, 0, 0, 4) }, SizeType.AutoSize);
        Add(root, grid, SizeType.AutoSize);
        Add(root, actions, SizeType.AutoSize);
        Add(root, status, SizeType.AutoSize);
        Add(root, log, SizeType.Percent);
        Add(root, new Label { Text = "Static props only in this version: no collision or LODs yet.", AutoSize = true, ForeColor = SystemColors.GrayText, Font = new Font("Segoe UI", 8f), Margin = new Padding(0, 6, 0, 0) }, SizeType.AutoSize);
        Controls.Add(root);
        AcceptButton = import;

        fbx.TextChanged += (_, _) => ApplyDefaults();
        name.TextChanged += (_, _) => { if (!settingDefaults) nameIsDefault = name.Text.Length == 0; ApplyDefaults(); };
        output.TextChanged += (_, _) => { if (!settingDefaults) outIsDefault = output.Text.Length == 0; };
        game.TextChanged += (_, _) => CheckGame();
        import.Click += async (_, _) => await RunImport();
        compress.Click += (_, _) => CompressPicked();
        openOut.Click += (_, _) => { if (Directory.Exists(lastOut)) Process.Start("explorer.exe", "\"" + lastOut + "\""); };

        AllowDrop = true;
        DragEnter += (_, e) => e.Effect = DroppedFbx(e) != null || DroppedTpacs(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        // dropped .tpac files are compressed; an .fbx or folder goes into the import field
        DragDrop += (_, e) => { var t = DroppedTpacs(e); if (t.Length > 0) CompressPicked(t); else if (DroppedFbx(e) is string f) fbx.Text = f; };

        game.Text = Program.SteamGame;
        if (!string.IsNullOrEmpty(fbxPath)) fbx.Text = Path.GetFullPath(fbxPath);
    }

    static void Add(TableLayoutPanel root, Control c, SizeType size)
    {
        root.RowStyles.Add(new RowStyle(size, 100));
        if (c.Dock == DockStyle.None && size == SizeType.AutoSize) c.Anchor = AnchorStyles.Left;
        root.Controls.Add(c, 0, root.RowCount++);
    }

    TextBox Row(string label, Action browse)
    {
        int r = grid.RowCount++;
        var box = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 0, 12, 0) }, 0, r);
        grid.Controls.Add(box, 1, r);
        if (browse == null) { grid.SetColumnSpan(box, 2); return box; }
        var b = new Button { Text = "Browse...", AutoSize = true, Anchor = AnchorStyles.Left };
        b.Click += (_, _) => browse();
        grid.Controls.Add(b, 2, r);
        return box;
    }

    void Span(Control c, int col, int span)
    {
        grid.Controls.Add(c, col, grid.RowCount++);
        grid.SetColumnSpan(c, span);
    }

    void PickFile(TextBox box, string filter)
    {
        using var d = new OpenFileDialog { Filter = filter };
        try { var dir = Path.GetDirectoryName(box.Text.Length > 0 ? box.Text : fbx.Text); if (Directory.Exists(dir)) d.InitialDirectory = dir; } catch { }
        if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.FileName;
    }

    void PickFolder(TextBox box)
    {
        using var d = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Select folder" };
        if (Directory.Exists(box.Text)) d.SelectedPath = box.Text;
        if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath;
    }

    static string DroppedFbx(DragEventArgs e) =>
        (e.Data?.GetData(DataFormats.FileDrop) as string[])?.FirstOrDefault(f => f.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) || Directory.Exists(f));

    static string[] DroppedTpacs(DragEventArgs e) =>
        (e.Data?.GetData(DataFormats.FileDrop) as string[])?.Where(f => f.EndsWith(".tpac", StringComparison.OrdinalIgnoreCase) && File.Exists(f)).ToArray() ?? Array.Empty<string>();

    bool IsFolder => Directory.Exists(fbx.Text.Trim().Trim('"'));

    void ApplyDefaults()
    {
        if (settingDefaults) return;
        settingDefaults = true;
        try
        {
            string f = fbx.Text.Trim().Trim('"');
            bool folder = IsFolder;
            // folder mode: names come from each file, overrides would hit every model
            name.Enabled = diffuse.Enabled = normal.Enabled = specular.Enabled = !folder;
            if (folder)
            {
                name.Text = "(each FBX file's name)";
                if (outIsDefault) output.Text = Path.Combine(f, Path.GetFileName(Path.TrimEndingDirectorySeparator(f)) + "_tpac");
                return;
            }
            if (name.Text == "(each FBX file's name)") name.Text = "";
            if (nameIsDefault) name.Text = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
            if (outIsDefault)
            {
                string dir = Path.GetDirectoryName(f);
                output.Text = string.IsNullOrEmpty(dir) || name.Text.Trim().Length == 0 ? "" : Path.Combine(dir, name.Text.Trim() + "_tpac");
            }
        }
        catch (ArgumentException) { } // half-typed path with invalid characters
        finally { settingDefaults = false; }
    }

    void CheckGame()
    {
        bool ok = false;
        try { ok = File.Exists(Path.Combine(game.Text.Trim(), "Modules", "Native", "AssetPackages", "materials.tpac")); } catch { }
        gameWarning.Visible = !ok;
    }

    async Task RunImport()
    {
        static string Opt(TextBox t) { var s = t.Text.Trim().Trim('"'); return s.Length == 0 ? null : s; }
        string f = Opt(fbx), n = Opt(name), o = Opt(output);
        bool folder = f != null && Directory.Exists(f);
        if (f == null || !(folder || File.Exists(f))) { Fail("Choose an existing FBX file or folder."); return; }
        if (!folder && n == null) { Fail("Enter an asset name."); return; }
        if (o == null) { Fail("Choose an output module folder."); return; }

        var opt = new Importer.Options
        {
            Fbx = Path.GetFullPath(f), Name = folder ? null : n, Out = Path.GetFullPath(o), Game = Opt(game) ?? Program.SteamGame,
            Diffuse = folder ? null : Opt(diffuse), Normal = folder ? null : Opt(normal), Specular = folder ? null : Opt(specular),
            MaxSize = (int)maxSize.SelectedItem, FlipGreen = flipGreen.Checked, Scale = (float)scale.Value, Compress = compressOut.Checked,
        };

        log.Clear();
        SetStatus("Importing...", SystemColors.ControlText);
        SetBusy(true);
        openOut.Enabled = false;
        TextWriter oldOut = Console.Out, oldErr = Console.Error;
        var writer = new LogWriter(log);
        Console.SetOut(writer); Console.SetError(writer);
        try
        {
            int r = await Task.Run(() => folder ? Importer.RunBatch(opt) : Importer.Run(opt));
            if (r != 0 && !folder) throw new Exception("import failed (exit code " + r + ")");
            if (IsDisposed) return;
            lastOut = opt.Out;
            if (r != 0)   // batch: the good files are written, so the folder is still worth opening
            {
                SetStatus("Some files failed (see the log); the others are in " + opt.Out, Color.DarkOrange);
                openOut.Enabled = true;
                return;
            }
            // Importer may sanitise the name, so only promise the .tpac path when the file is really there
            string tpac = folder ? opt.Out : Path.Combine(opt.Out, "AssetPackages", n + ".tpac");
            SetStatus("Done: " + (File.Exists(tpac) ? tpac : opt.Out), Good);
            openOut.Enabled = true;
        }
        catch (Exception e)
        {
            if (IsDisposed) return;
            log.AppendText("error: " + e.Message + Environment.NewLine);
            SetStatus("Error: " + e.Message, Bad);
        }
        finally
        {
            Console.SetOut(oldOut); Console.SetError(oldErr);
            if (!IsDisposed) SetBusy(false);
        }
    }

    // lossless shrink of existing packages; copies go to <package folder>\compressed\, originals are not touched
    async void CompressPicked(string[] files = null)
    {
        if (files == null)
        {
            using var dlg = new OpenFileDialog { Filter = "Bannerlord packages (*.tpac)|*.tpac", Multiselect = true, Title = "Choose .tpac files to compress" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            files = dlg.FileNames;
        }
        if (!compress.Enabled) return;   // already busy
        // each file goes to its own folder's compressed\, so same-named files from different folders never collide
        string OutOf(string f) => Path.Combine(Path.GetDirectoryName(f), "compressed");
        string outDir = OutOf(files[0]);
        log.Clear();
        SetStatus("Compressing...", SystemColors.ControlText);
        bool strip = stripEdit.Checked;
        SetBusy(true); openOut.Enabled = false;
        var writer = new LogWriter(log);
        try
        {
            var (a, b) = await Task.Run(() =>
            {
                long x = 0, y = 0;
                foreach (var f in files) { var (p, q) = Compress.Run(f, Path.Combine(OutOf(f), Path.GetFileName(f)), writer.WriteLine, strip); x += p; y += q; }
                return (x, y);
            });
            if (IsDisposed) return;
            lastOut = outDir;
            bool oneDir = files.Select(OutOf).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1;
            SetStatus($"Done: {a / 1048576.0:F1} MB -> {b / 1048576.0:F1} MB, in " + (oneDir ? outDir : "a compressed folder next to each file"), Good);
            openOut.Enabled = true;
        }
        catch (Exception e)
        {
            if (IsDisposed) return;
            log.AppendText("error: " + e.Message + Environment.NewLine);
            SetStatus("Error: " + e.Message, Bad);
        }
        finally { if (!IsDisposed) SetBusy(false); }
    }

    void Fail(string message) => SetStatus(message, Bad);

    void SetStatus(string text, Color color) { status.ForeColor = color; status.Text = text; }

    void SetBusy(bool busy)
    {
        grid.Enabled = import.Enabled = compress.Enabled = AllowDrop = !busy;
        UseWaitCursor = busy;
    }

    // Console output of the importer, marshalled to the UI thread
    sealed class LogWriter : TextWriter
    {
        readonly TextBox box;
        public LogWriter(TextBox box) { this.box = box; }
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) => Write(value.ToString());
        public override void Write(string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            value = value.Replace("\r\n", "\n").Replace("\n", "\r\n");
            try { if (box.IsHandleCreated && !box.IsDisposed) box.BeginInvoke(() => box.AppendText(value)); }
            catch (InvalidOperationException) { } // window closed mid-import
        }
        public override void WriteLine(string value) => Write(value + "\n");
    }
}
