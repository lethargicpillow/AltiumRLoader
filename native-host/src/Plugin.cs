using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DXP;
using RT_ClientServerInterface;

// The factory name and DXP signatures follow the public LibrarySearch integration
// reference. This probe has its own module, UI, logging and deployment.
namespace CSharpPlugin
{
    [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class PluginFactory
    {
        public object InvokePluginFactory(IClient client)
        {
            AltiumRLoaderHost.Trace.Write("factory entered; CLR=" + Environment.Version + "; " + AltiumRLoaderHost.BuildIdentity.Description);
            try { return new AltiumRLoaderHost.LoaderModule(); }
            catch (Exception ex) { AltiumRLoaderHost.Trace.Write(ex.ToString()); throw; }
        }
    }
}

namespace AltiumRLoaderHost
{
    internal static class BuildIdentity
    {
        internal static readonly System.Reflection.Assembly Assembly = typeof(BuildIdentity).Assembly;
        internal static string Revision => ((System.Reflection.AssemblyInformationalVersionAttribute)
            System.Attribute.GetCustomAttribute(Assembly,typeof(System.Reflection.AssemblyInformationalVersionAttribute)))?.InformationalVersion ?? "unknown";
        internal static string Description => "version=" + Revision + "; MVID=" + Assembly.ManifestModule.ModuleVersionId + "; path=" + Assembly.Location;
    }

    internal static class Trace
    {
        internal static void Write(string message)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AltiumRLoader");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "host.log"), DateTime.Now.ToString("O") + " " + message + Environment.NewLine);
            }
            catch { /* Diagnostics must never break the host. */ }
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class LoaderModule : ServerModule
    {
        internal new const string ModuleName = "AltiumRLoader";
        private IServerView panel;
        private bool registrationAttempted;
        private bool registered;

        public LoaderModule() : base(ModuleName) { Trace.Write("module created"); }
        protected override IServerDocument NewDocumentInstance(string kind, string filename) { return null; }
        protected override void InitializeCommands()
        {
            ((CommandLauncher)CommandLauncher).RegisterCommand("ShowLoader", ShowLoader, null);
            Trace.Write("command registered");
        }
        private void RegisterPanel()
        {
            if (registered) return;
            if (GlobalVars.Client.GetServerViewFromName(ModuleName) == null)
                GlobalVars.Client.AddServerView(CreateServerView(ModuleName));
            registered = true;
            Trace.Write("panel registered");
        }
        public override void ApplicationIdle()
        {
            if (registrationAttempted) return;
            registrationAttempted = true;
            try { RegisterPanel(); }
            catch (Exception ex) { Trace.Write("panel registration failed: " + ex); }
        }
        private void ShowLoader(IServerDocumentView view, StringBuilder parameters)
        {
            try
            {
                RegisterPanel();
                GlobalVars.GUIManager.SetPanelVisibleInCurrentForm(ModuleName, true);
                GlobalVars.GUIManager.SetPanelActiveInCurrentForm(ModuleName);
                Trace.Write("show command returned");
            }
            catch (Exception ex) { Trace.Write("show failed: " + ex); MessageBox.Show(ex.Message, ModuleName); }
        }
        public override IServerView CreateServerView(string name)
        {
            if (panel == null)
            {
                panel = new LoaderPanelView();
                AddServerView(panel);
                Trace.Write("server view created");
            }
            return panel;
        }
    }

    public class LoaderPanelView : ServerPanelView
    {
        public LoaderPanelView() : base(new LoaderForm(), LoaderModule.ModuleName, LoaderModule.ModuleName) { }
    }

    public sealed class LoaderForm : ServerPanelForm
    {
        private readonly TextBox query = new TextBox { Dock = DockStyle.Fill };
        private readonly CheckBox samac = new CheckBox { Text = "SamacSys", AutoSize = true };
        private readonly CheckBox easy = new CheckBox { Text = "EasyEDA", AutoSize = true, Checked = true };
        private readonly CheckBox snap = new CheckBox { Text = "SnapMagic", AutoSize = true, Checked = true };
        private readonly Button search = new Button { Text = "Search", AutoSize = true };
        private readonly Button fetch = new Button { Text = "Download model", AutoSize = true, Enabled = false };
        private readonly Button place = new Button { Text = "Add to design", AutoSize = true, Enabled = false };
        private readonly Button cancel = new Button { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly DataGridView results = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None, AutoGenerateColumns = false };
        private readonly TextBox details = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
        private readonly TextBox reference = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox status = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
        private CancellationTokenSource pending;
        private CapturedLibrary captured;
        private bool placing;
        private bool populating;
        private Hit lastSelection;
        private CancellationTokenSource previewPending;
        private readonly PictureBox[] pictures = new PictureBox[3];
        private readonly Label[] previewStates = new Label[3];
        private readonly Button moreInfo = new Button { Text = "More information", AutoSize = true, Enabled = false };
        private readonly ComboBox theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
        private Hit SelectedHit => results.SelectedRows.Count == 1 ? results.SelectedRows[0].Tag as Hit : null;

        private sealed record Hit(string Source, string Id, string Mpn, string Manufacturer, string Description, string Package, bool? Ecad, bool? Model3d)
        {
            public override string ToString() => $"{Mpn} — {Manufacturer} [{Source}]";
        }
        private sealed record CapturedLibrary(Hit Hit, string Path, string Sha256, string OriginalName);

        public LoaderForm()
        {
            Text = "AltiumRLoader";
            Width = 430; Height = 650;
            AutoScaleMode = AutoScaleMode.Font;
            Font = SystemFonts.MessageBoxFont;
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(6) };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute,56));
            Controls.Add(shell);
            var pages = new Panel { Dock = DockStyle.Fill };
            shell.Controls.Add(pages,0,0);
            var components = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var settings = new Panel { Dock = DockStyle.Fill, Visible = false, AutoScroll = true };
            var help = new Panel { Dock = DockStyle.Fill, Visible = false };
            pages.Controls.AddRange(new Control[]{components,settings,help});
            var navigation = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            var pageList = new[]{components,settings,help};
            for (int i=0;i<3;i++)
            {
                int index=i;
                navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                var button = new Button { Text = new[]{"Components","Settings","Help"}[i], Dock = DockStyle.Fill, AutoSize = true, MinimumSize = new Size(0,34) };
                button.Click += (_,_) => { for(int j=0;j<3;j++) pageList[j].Visible = j==index; pageList[index].BringToFront(); };
                navigation.Controls.Add(button,i,0);
            }
            shell.Controls.Add(navigation,0,1);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9, MinimumSize = new Size(0,465) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,94));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,144));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            components.Controls.Add(layout);
            var searchLine = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, RowCount = 1 };
            searchLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            searchLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            query.PlaceholderText = "Part number / keywords";
            searchLine.Controls.Add(query,0,0); searchLine.Controls.Add(search,1,0); searchLine.Controls.Add(cancel,2,0);
            layout.Controls.Add(searchLine,0,0);
            var sources = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
            var all = new Button { Text = "All", AutoSize = true };
            all.Click += (_,_) => samac.Checked = easy.Checked = snap.Checked = true;
            sources.Controls.AddRange(new Control[]{samac,easy,snap,all});
            layout.Controls.Add(sources,0,1);
            layout.Controls.Add(new Label { Text = "RESULTS", AutoSize = true },0,2);
            foreach (var column in new[]{("MPN",34f),("Manufacturer",29f),("Source",23f),("ECAD",14f),("3D",12f)})
                results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = column.Item1, FillWeight = column.Item2, MinimumWidth = 34, SortMode = DataGridViewColumnSortMode.NotSortable });
            results.RowTemplate.Height = Math.Max(24,Font.Height+8);
            layout.Controls.Add(results,0,3);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
            actions.Controls.AddRange(new Control[]{moreInfo,fetch,place});
            layout.Controls.Add(actions,0,4);
            layout.Controls.Add(details,0,5);
            var previews = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            var titles = new[]{"Symbol","Footprint","3D model"};
            for (int i=0;i<3;i++)
            {
                int index=i;
                previews.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                var tile = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(3), CellBorderStyle = TableLayoutPanelCellBorderStyle.Single };
                tile.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tile.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                tile.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                tile.Controls.Add(new Label { Text = titles[i], TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Top, AutoSize = true },0,0);
                pictures[i] = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, Cursor = Cursors.Hand };
                pictures[i].Click += (_,_) => ShowPreview(index,titles[index]);
                tile.Controls.Add(pictures[i],0,1);
                previewStates[i] = new Label { Text = "Select component", AutoSize = true, Dock = DockStyle.Top, TextAlign = ContentAlignment.MiddleCenter };
                tile.Controls.Add(previewStates[i],0,2);
                previews.Controls.Add(tile,i,0);
            }
            layout.Controls.Add(previews,0,6);
            void ResizePreviewRow() { layout.RowStyles[6].Height = Math.Max(96,Math.Min(204,(layout.ClientSize.Width-24)/3+38)); }
            layout.SizeChanged += (_,_) => ResizePreviewRow();
            ResizePreviewRow();
            var refLine = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1 };
            refLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            refLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            refLine.Controls.Add(new Label { Text = "Library reference", AutoSize = true, Anchor = AnchorStyles.Left },0,0);
            refLine.Controls.Add(reference,1,0);
            layout.Controls.Add(refLine,0,7);
            layout.Controls.Add(status,0,8);
            var settingsLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
            settings.Controls.Add(settingsLayout);
            settingsLayout.Controls.Add(new Label { Text = "Appearance", AutoSize = true });
            theme.Items.AddRange(new object[]{"Dark","Light","System"});
            theme.SelectedIndex = ReadTheme();
            settingsLayout.Controls.Add(theme);
            var importCbTest = new Button { Text = "Import CB JSON (SDK test)", Dock = DockStyle.Top, AutoSize = true };
            importCbTest.Click += (_,_) =>
            {
                if (pending != null || placing || IsDisposed) return;
                placing = true;
                importCbTest.Enabled = false;
                try { CbSdkImport.RunDialog(this); }
                catch (Exception ex) { Trace.Write("CB SDK test failed: " + ex); MessageBox.Show(this, ex.Message, "CB SDK test", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                finally { placing = false; if (!IsDisposed) importCbTest.Enabled = true; }
            };
            settingsLayout.Controls.Add(importCbTest);
            settingsLayout.Controls.Add(new TextBox { Dock = DockStyle.Top, Multiline = true, ReadOnly = true, Height = 190, ScrollBars = ScrollBars.Vertical,
                Text = "UI revision 0.1.1\r\nBuild: " + BuildIdentity.Revision + "\r\nLoaded DLL: " + BuildIdentity.Assembly.Location + "\r\nWorker folder: " + WorkerDirectory() + Environment.NewLine +
                    "SnapMagic: persistent browser profile; Remember password uses the browser password manager. Forget sign-in clears the profile." + Environment.NewLine +
                    "SamacSys: existing Windows Credential Manager account." + Environment.NewLine +
                    "EasyEDA: search only in this panel." });
            help.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Text = "GETTING STARTED\r\n\r\nSelect sources and search. Select a result to inspect real preview images. Click an image to enlarge.\r\n\r\nSNAPMAGIC\r\nDownload model opens the provider browser. Sign in if requested, choose Altium; the browser closes after capture.\r\n\r\nADD TO DESIGN\r\nSave a test SchDoc in a PCB project, verify the exact library reference, and attach/place the captured IntLib. Run ECO to confirm the footprint. ZIP/LIA and other providers are not yet importable here." });
            theme.SelectedIndexChanged += (_,_) => { ApplyTheme(this); SaveTheme(); };
            ApplyTheme(this);
            moreInfo.Click += (_,_) => OpenInformation();
            search.Click += async (_,_) => await Run(SearchAsync);
            query.KeyDown += async (_,e) => { if (e.KeyCode == Keys.Enter && pending == null) { e.SuppressKeyPress = true; await Run(SearchAsync); } };
            fetch.Click += async (_,_) => await Run(FetchAsync);
            cancel.Click += (_,_) => pending?.Cancel();
            results.SelectionChanged += (_,_) =>
            {
                if (populating || pending != null) return;
                SelectionChanged();
            };
            place.Click += (_,_) => { try { Place(); } catch (Exception ex) { Trace.Write("Placement failed: "+ex.GetType().Name+"; "+ex.Message); Report(ex.Message); } };
            Disposed += (_,_) => { pending?.Cancel(); previewPending?.Cancel(); foreach(var p in pictures) { if(p!=null) p.Image?.Dispose(); } };
            Trace.Write("ALL-style panel constructed; " + BuildIdentity.Description);
            Report("Ready | " + BuildIdentity.Revision);
        }

        private static string WorkerDirectory()
        {
            var location = typeof(LoaderForm).Assembly.Location;
            if (string.IsNullOrEmpty(location)) throw new InvalidOperationException("Cannot resolve host installation path.");
            return Path.Combine(Path.GetDirectoryName(location), "AltiumRLoader.Workers");
        }
        private void Report(string message) { if (!IsDisposed) status.Text = message; }
        private void SelectionChanged()
        {
            var hit = SelectedHit;
            if (!ReferenceEquals(hit,lastSelection))
            {
                lastSelection = hit;
                if (captured != null && !ReferenceEquals(captured.Hit,hit)) { captured=null; reference.Clear(); }
                StartPreviews();
            }
            UpdateSelection();
        }
        private void UpdateSelection()
        {
            if (IsDisposed) return;
            var hit = SelectedHit;
            details.Text = hit == null ? "" : $"{hit.Mpn}\r\n{hit.Manufacturer}\r\n{hit.Description}\r\nPackage: {hit.Package}\r\nECAD: {hit.Ecad?.ToString() ?? "unknown"}; 3D: {hit.Model3d?.ToString() ?? "unknown"}";
            moreInfo.Enabled = hit?.Source == "snap_magic";
            fetch.Enabled = pending == null && hit?.Source == "snap_magic" && hit.Ecad != false;
            place.Enabled = pending == null && captured != null && ReferenceEquals(captured.Hit,hit)
                && Path.GetExtension(captured.Path).Equals(".intlib",StringComparison.OrdinalIgnoreCase);
        }
        private async Task Run(Func<CancellationToken,Task> operation)
        {
            if (pending != null || IsDisposed) return;
            using var cts = new CancellationTokenSource();
            pending = cts;
            var before = SelectedHit;
            search.Enabled = fetch.Enabled = place.Enabled = results.Enabled = false;
            cancel.Enabled = true;
            try { await operation(cts.Token); }
            catch (OperationCanceledException) { Report("Cancelled or worker timed out."); }
            catch (Exception ex) { Trace.Write("Operation failed: "+ex.GetType().Name+"; "+ex.Message); Report(ex.Message); }
            finally
            {
                if (!IsDisposed)
                {
                    // Ignore transient grid selection notifications during disable/enable.
                    // Restore the exact captured row if the grid lost selection.
                    search.Enabled = results.Enabled = true;
                    if (captured != null && ReferenceEquals(captured.Hit,before) && SelectedHit == null)
                    {
                        foreach (DataGridViewRow row in results.Rows)
                            if (ReferenceEquals(row.Tag,before))
                            { results.CurrentCell=row.Cells[0]; row.Selected=true; break; }
                    }
                    cancel.Enabled = false;
                }
                pending = null;
                if (!IsDisposed) SelectionChanged();
            }
        }
        private static async Task<(int Exit,string Output)> RunWorker(string relative, IEnumerable<string> args, TimeSpan timeout, CancellationToken token)
        {
            string path = Path.Combine(WorkerDirectory(),relative);
            if (!File.Exists(path)) throw new InvalidOperationException("Worker is missing: " + relative);
            var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(path),
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var process = new Process { StartInfo = info };
            token.ThrowIfCancellationRequested();
            if (!process.Start()) throw new InvalidOperationException("Worker did not start.");
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(deadline.Token);
                await Task.WhenAll(output,errors).WaitAsync(deadline.Token);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree:true); } catch { }
                throw;
            }
            if (output.Result.Length > 16 * 1024 * 1024) throw new InvalidDataException("Worker response too large.");
            // Do not display raw worker stderr, which may contain local paths or provider diagnostics.
            return (process.ExitCode,output.Result);
        }
        private static string Str(JsonElement item,string name)
            => item.TryGetProperty(name,out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        private static bool? Flag(JsonElement item,string name)
            => item.TryGetProperty(name,out var v) ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;
        private async Task SearchAsync(CancellationToken token)
        {
            string text = query.Text.Trim();
            if (text.Length == 0 || text.Length > 100 || text.Any(char.IsControl)) throw new InvalidOperationException("Enter a valid component query.");
            var sources = new List<string>();
            if (samac.Checked) sources.Add("samacsys");
            if (easy.Checked) sources.Add("easyeda");
            if (snap.Checked) sources.Add("snapmagic");
            if (sources.Count == 0) throw new InvalidOperationException("Select at least one source.");
            captured = null; lastSelection = null; populating=true; try { results.Rows.Clear(); } finally { populating=false; } reference.Clear(); UpdateSelection(); StartPreviews(); Report("Searching...");
            var r = await RunWorker("altiumrloader-core.exe",new[]{"catalog-search",string.Join(",",sources),text},TimeSpan.FromSeconds(150),token);
            token.ThrowIfCancellationRequested();
            if (IsDisposed) return;
            using var json = JsonDocument.Parse(r.Output);
            var messages = new List<string>();
            populating=true;
            try {
            foreach (var group in json.RootElement.EnumerateArray())
            {
                string source = Str(group,"source");
                string error = Str(group,"error");
                if (error.Length != 0) { messages.Add(source + ": " + error); continue; }
                int count = 0;
                foreach (var row in group.GetProperty("items").EnumerateArray())
                {
                    if (Str(row,"source") != source) throw new InvalidDataException("Source mismatch.");
                    var hit = new Hit(source,Str(row,"id"),Str(row,"mpn"),Str(row,"manufacturer"),
                        Str(row,"description"),Str(row,"package"),Flag(row,"ecad"),Flag(row,"model_3d"));
                    int index = results.Rows.Add(hit.Mpn,hit.Manufacturer,SourceLabel(hit.Source),Mark(hit.Ecad),Mark(hit.Model3d));
                    results.Rows[index].Tag=hit;
                    count++;
                }
                messages.Add(source + ": " + count);
            }
            if(results.Rows.Count>0) { results.ClearSelection(); results.CurrentCell=results.Rows[0].Cells[0]; results.Rows[0].Selected=true; }
            } finally { populating=false; }
            SelectionChanged();
            Report(string.Join(Environment.NewLine,messages));
        }
        private static string SourceLabel(string value) => value switch { "snap_magic"=>"SnapMagic", "samac_sys"=>"SamacSys", "easy_eda"=>"EasyEDA", _=>value };
        private static string Mark(bool? flag) => flag==true?"Yes":flag==false?"No":"?";
        private static string ThemeFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AltiumRLoader","appearance.txt");
        private static int ReadTheme()
        {
            try { if(File.Exists(ThemeFile) && int.TryParse(File.ReadAllText(ThemeFile),out int n) && n>=0 && n<=2) return n; } catch { }
            return 0;
        }
        private void SaveTheme()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(ThemeFile)); File.WriteAllText(ThemeFile,theme.SelectedIndex.ToString()); }
            catch { Report("Could not save appearance setting."); }
        }
        private void ApplyTheme(Control control)
        {
            bool dark=theme.SelectedIndex==0, light=theme.SelectedIndex==1;
            Color bg=dark?Color.FromArgb(52,52,52):light?Color.FromArgb(244,244,244):SystemColors.Control;
            Color fg=dark?Color.FromArgb(231,231,231):light?Color.FromArgb(30,30,30):SystemColors.ControlText;
            Color field=dark?Color.FromArgb(38,38,38):light?Color.White:SystemColors.Window;
            Color accent=dark?Color.FromArgb(58,100,143):SystemColors.Highlight;
            control.ForeColor=fg;
            control.BackColor=control is PictureBox p?(p.Image==null?field:Color.White):control is TextBox or ComboBox?field:bg;
            if(control is Button button)
            {
                button.FlatStyle=FlatStyle.Flat; button.UseVisualStyleBackColor=false;
                button.FlatAppearance.BorderColor=dark?Color.FromArgb(90,90,90):SystemColors.ControlDark;
                button.BackColor=ReferenceEquals(button,place)?accent:dark?Color.FromArgb(68,68,68):bg;
                if(ReferenceEquals(button,place)) button.ForeColor=Color.White;
            }
            if(control is CheckBox check) { check.UseVisualStyleBackColor=false; check.FlatStyle=FlatStyle.Flat; }
            if(control is DataGridView grid)
            {
                grid.EnableHeadersVisualStyles=false; grid.BackgroundColor=field; grid.GridColor=dark?Color.FromArgb(73,73,73):SystemColors.ControlLight;
                grid.DefaultCellStyle.BackColor=field; grid.DefaultCellStyle.ForeColor=fg;
                grid.DefaultCellStyle.SelectionBackColor=accent; grid.DefaultCellStyle.SelectionForeColor=Color.White;
                grid.ColumnHeadersDefaultCellStyle.BackColor=bg; grid.ColumnHeadersDefaultCellStyle.ForeColor=fg;
                grid.AlternatingRowsDefaultCellStyle.BackColor=dark?Color.FromArgb(45,45,45):light?Color.FromArgb(246,246,246):field;
            }
            foreach(Control child in control.Controls) ApplyTheme(child);
        }
        private void OpenInformation()
        {
            try
            {
                var hit=SelectedHit;
                if(hit?.Source!="snap_magic") return;
                string url=$"https://www.snapeda.com/parts/{Segment(hit.Mpn)}/{Segment(hit.Manufacturer)}/view-part/";
                Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
            }
            catch(Exception ex) { Report(ex.Message); }
        }
        private void ShowPreview(int index,string title)
        {
            if(pictures[index].Image==null) return;
            using var image=new Bitmap(pictures[index].Image);
            using var dialog=new Form { Text=title, Width=700,Height=580,StartPosition=FormStartPosition.CenterParent };
            dialog.Controls.Add(new PictureBox { Dock=DockStyle.Fill,Image=image,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.White });
            dialog.ShowDialog(this);
        }
        private async void StartPreviews()
        {
            previewPending?.Cancel();
            previewPending=null;
            var hit=SelectedHit;
            for(int i=0;i<3;i++)
            {
                var old=pictures[i].Image; pictures[i].Image=null; old?.Dispose();
                pictures[i].BackColor=theme.SelectedIndex==0?Color.FromArgb(38,38,38):Color.White;
                previewStates[i].Text=hit==null?"Select component":hit.Source=="easy_eda"?"Not supported":"Loading...";
            }
            if(hit==null || hit.Source=="easy_eda" || IsDisposed) return;
            using var cts=new CancellationTokenSource();
            previewPending=cts;
            try
            {
                var r=await RunWorker("altiumrloader-core.exe",new[]{"catalog-preview",hit.Source,hit.Id,hit.Mpn,hit.Manufacturer},TimeSpan.FromSeconds(75),cts.Token);
                if(cts.IsCancellationRequested || IsDisposed || !ReferenceEquals(SelectedHit,hit) || !ReferenceEquals(previewPending,cts)) return;
                if(r.Exit!=0) throw new InvalidDataException("Preview worker failed.");
                using var data=JsonDocument.Parse(r.Output);
                var rows=data.RootElement;
                if(rows.GetArrayLength()!=3) throw new InvalidDataException("Invalid preview response.");
                for(int i=0;i<3;i++)
                {
                    var item=rows[i];
                    string encoded=Str(item,"png");
                    if(encoded.Length==0) { previewStates[i].Text=Str(item,"error"); continue; }
                    try
                    {
                        pictures[i].Image=PreviewBitmap.Decode(encoded);
                        pictures[i].BackColor=Color.White;
                        Trace.Write("Preview decoded: "+hit.Source+"; "+hit.Id+"; tile="+i+"; "+pictures[i].Image.Width+"x"+pictures[i].Image.Height);
                        previewStates[i].Text="Click to enlarge";
                    }
                    catch (Exception ex) { Trace.Write("Preview decode failed: "+hit.Source+"; "+hit.Id+"; tile="+i+"; "+ex.GetType().Name); previewStates[i].Text="Invalid preview"; }
                }
            }
            catch(OperationCanceledException) { if(!cts.IsCancellationRequested && !IsDisposed && ReferenceEquals(previewPending,cts)) foreach(var label in previewStates) label.Text="Timed out"; }
            catch { if(!cts.IsCancellationRequested && !IsDisposed && ReferenceEquals(previewPending,cts)) foreach(var label in previewStates) label.Text="Unavailable"; }
            finally { if(ReferenceEquals(previewPending,cts)) previewPending=null; }
        }
        private static string Segment(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text is "." or ".." || text.Any(c => char.IsControl(c) || c == '/' || c == '\\'))
                throw new InvalidOperationException("Component URL cannot be built from this result.");
            return Uri.EscapeDataString(text);
        }
        private async Task FetchAsync(CancellationToken token)
        {
            if (SelectedHit is not Hit hit || hit.Source != "snap_magic" || hit.Ecad == false) return;
            captured = null; reference.Clear();
            string url = $"https://www.snapeda.com/parts/{Segment(hit.Mpn)}/{Segment(hit.Manufacturer)}/view-part/";
            string captureId = Guid.NewGuid().ToString("N");
            Trace.Write("Browser capture started: "+captureId+"; "+hit.Source+"; "+hit.Id);
            Report("Choose Altium in the browser. The window closes automatically after download.");
            var r = await RunWorker(Path.Combine("browser","BrowserProbe.exe"),new[]{url,captureId},TimeSpan.FromMinutes(15),token);
            token.ThrowIfCancellationRequested();
            if (IsDisposed) return;
            Trace.Write("Browser capture exited: "+captureId+"; exit="+r.Exit+"; output characters="+r.Output.Length);
            if (r.Exit != 0) throw new InvalidOperationException("Browser closed without a successful capture.");
            if (SelectedHit != null && !ReferenceEquals(SelectedHit,hit)) throw new InvalidOperationException("Selected component changed during capture.");
            using var json = JsonDocument.Parse(r.Output.Trim());
            var record = json.RootElement;
            string ext = Str(record,"extension").ToLowerInvariant();
            if (ext is not (".intlib" or ".schlib" or ".pcblib" or ".zip" or ".lia")) throw new InvalidDataException("Unexpected capture extension.");
            string expected = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AltiumRLoader","browser-probe","captures",captureId,"model"+ext));
            string actual = Path.GetFullPath(Str(record,"path"));
            if (!string.Equals(actual,expected,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("CapturedLibrary path mismatch.");
            var file = new FileInfo(actual);
            if (!file.Exists || file.Length <= 0 || file.Length > 64L*1024*1024 || file.Length != record.GetProperty("bytes").GetInt64()
                || (file.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("CapturedLibrary file mismatch.");
            if (!string.Equals(Str(record,"source_filename"),hit.Mpn+ext,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Downloaded filename does not identify the selected MPN; retained in captures, not eligible for placement.");
            // The file is not a trusted library merely because its header matched.
            // Keep the exact hash to detect changes before the explicit placement test.
            string hash = Hash(actual);
            captured = new CapturedLibrary(hit,actual,hash,Str(record,"source_filename"));
            reference.Text = hit.Mpn;
            Trace.Write("Capture accepted: "+captureId+"; "+ext+"; bytes="+file.Length);
            Report("Downloaded " + ext + " (" + file.Length + " bytes). " +
                (ext == ".intlib" ? "Click Add to design." : "Import of this format is not implemented."));
        }
        private static string Hash(string path)
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
        }
        // Preserve the provider library name. Copy the complete IntLib, not just
        // the symbol, to a project-owned path before asking Altium to place it.
        // Never overwrite a pre-existing, different library.
        private static string CopyToProject(CapturedLibrary item, string projectFile)
        {
            string filename = item.OriginalName;
            if (string.IsNullOrWhiteSpace(filename) || filename != Path.GetFileName(filename)
                || filename.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || !filename.EndsWith(".intlib", StringComparison.OrdinalIgnoreCase)
                || filename.EndsWith(" ", StringComparison.Ordinal))
                throw new InvalidDataException("Invalid original IntLib filename.");
            if (item.Hit.Source != "snap_magic" || item.Hit.Id.Length == 0
                || !item.Hit.Id.All(c => c >= '0' && c <= '9'))
                throw new InvalidDataException("Invalid provider component ID.");
            string dir = Path.Combine(Path.GetDirectoryName(projectFile), "Libraries", "AltiumRLoader",
                "SnapMagic", item.Hit.Id, item.Sha256);
            string destination = Path.Combine(dir,filename);
            if (destination.IndexOf('|') >= 0) throw new InvalidOperationException("Project library path contains a command separator.");
            Directory.CreateDirectory(dir);
            if (!File.Exists(destination))
            {
                string temporary = Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
                try
                {
                    File.Copy(item.Path,temporary,false);
                    if (Hash(temporary) != item.Sha256) throw new InvalidDataException("Captured library changed during copy.");
                    File.Move(temporary,destination,false);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            if (Hash(destination) != item.Sha256) throw new InvalidDataException("Project library differs from the capture; no overwrite performed.");
            return destination;
        }

        private void Place()
        {
            if (pending != null || placing || captured == null || !ReferenceEquals(captured.Hit,SelectedHit)) return;
            var item = captured;
            string name = reference.Text.Trim();
            if (name.Length == 0 || name.IndexOfAny(new[]{'|','\r','\n','='}) >= 0 || item.Path.IndexOf('|') >= 0
                || !item.Path.EndsWith(".intlib",StringComparison.OrdinalIgnoreCase) || !File.Exists(item.Path) || Hash(item.Path) != item.Sha256)
                throw new InvalidOperationException("Invalid or changed library/reference.");
            var view = GlobalVars.Client.GetCurrentView();
            var doc = view == null ? null : view.GetOwnerDocument();
            if (doc == null || doc.GetBeingClosed() || !string.Equals(doc.GetKind(),"SCH",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Activate a test schematic first.");
            string document = doc.GetFileName();
            var workspace = GlobalVars.DXPWorkSpace;
            var targetDocument = workspace == null ? null : workspace.DM_GetDocumentFromPath(document);
            var project = targetDocument == null ? null : targetDocument.DM_Project();
            string projectPath = project == null ? "" : project.DM_ProjectFullPath();
            if (!File.Exists(document) || !File.Exists(projectPath) || !string.Equals(Path.GetExtension(projectPath),".PrjPcb",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save the active schematic as part of a PCB project before placement.");
            if (MessageBox.Show("Attach the complete IntLib to the active PCB project before placement.\r\nConfirm the exact symbol reference: " +
                name + "\r\nThe library has only preliminary signature validation. Use a test schematic.",
                "AltiumRLoader",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning) != DialogResult.OK) return;
            view = GlobalVars.Client.GetCurrentView();
            doc = view == null ? null : view.GetOwnerDocument();
            if (doc == null || doc.GetBeingClosed() || !string.Equals(doc.GetKind(),"SCH",StringComparison.OrdinalIgnoreCase)
                || !string.Equals(document,doc.GetFileName(),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Active schematic changed.");
            placing = true;
            try
            {
                // DXP access stays on the Altium UI thread. Re-resolve the project
                // after the confirmation; never attach to a newly focused project.
                workspace = GlobalVars.DXPWorkSpace;
                targetDocument = workspace == null ? null : workspace.DM_GetDocumentFromPath(document);
                project = targetDocument == null ? null : targetDocument.DM_Project();
                if (project == null || !string.Equals(project.DM_ProjectFullPath(),projectPath,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Active PCB project changed.");
                string library = CopyToProject(item,projectPath);
                bool attached = false;
                for (int i=0;i<project.DM_LogicalDocumentCount();i++)
                {
                    var member=project.DM_LogicalDocuments(i);
                    if (member!=null && string.Equals(member.DM_FullPath(),library,StringComparison.OrdinalIgnoreCase))
                    { attached=true; break; }
                    // Do not silently add an alternate revision of an identically named library.
                    if (member!=null && string.Equals(Path.GetFileName(member.DM_FullPath()),item.OriginalName,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Project already contains a different library with the same name.");
                }
                if (!attached)
                {
                    project.DM_AddSourceDocument(library);
                    for (int i=0;i<project.DM_LogicalDocumentCount();i++)
                    {
                        var member=project.DM_LogicalDocuments(i);
                        if (member!=null && string.Equals(member.DM_FullPath(),library,StringComparison.OrdinalIgnoreCase))
                        { attached=true; break; }
                    }
                }
                // Refuse to place a second unlinked symbol if the DXP project
                // manager does not expose the attached compiled library.
                if (!attached)
                    throw new InvalidOperationException("IntLib copied, but project membership could not be confirmed. Verify Libraries in Projects before placing.");
                Trace.Write("Project IntLib attached: "+Path.GetFileName(library));
                view = GlobalVars.Client.GetCurrentView();
                doc = view == null ? null : view.GetOwnerDocument();
                if (doc == null || doc.GetBeingClosed() || !string.Equals(doc.GetKind(),"SCH",StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(document,doc.GetFileName(),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Active schematic changed during library attachment.");
                view.SetFocus();
                Utils.RunCommand("IntegratedLibrary:PlaceLibraryComponent","LibReference="+name+"|Library="+library,view);
                Report("IntLib attached. Verify placement and ECO into PCB, then save the project.");
            }
            finally { placing = false; }
        }
    }
}
