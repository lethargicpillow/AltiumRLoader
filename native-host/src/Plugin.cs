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
            AltiumRLoaderHost.Trace.Write("factory entered; CLR=" + Environment.Version);
            try { return new AltiumRLoaderHost.LoaderModule(); }
            catch (Exception ex) { AltiumRLoaderHost.Trace.Write(ex.ToString()); throw; }
        }
    }
}

namespace AltiumRLoaderHost
{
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
        private readonly Button fetch = new Button { Text = "Download selected", AutoSize = true, Enabled = false };
        private readonly Button place = new Button { Text = "Test placement", AutoSize = true, Enabled = false };
        private readonly Button cancel = new Button { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly ListBox results = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        private readonly TextBox details = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
        private readonly TextBox reference = new TextBox { Dock = DockStyle.Fill };
        private readonly TextBox status = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
        private CancellationTokenSource pending;
        private Capture captured;
        private bool placing;

        private sealed record Hit(string Source, string Id, string Mpn, string Manufacturer, string Description, string Package, bool? Ecad, bool? Model3d)
        {
            public override string ToString() => $"{Mpn} — {Manufacturer} [{Source}]";
        }
        private sealed record Capture(Hit Hit, string Path, string Sha256);

        public LoaderForm()
        {
            Text = "AltiumRLoader";
            Width = 430; Height = 650;
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var components = new TabPage("Components");
            var settings = new TabPage("Settings");
            var help = new TabPage("Help");
            tabs.TabPages.AddRange(new[] { components, settings, help });
            Controls.Add(tabs);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(6) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach (var size in new[] { 30f, 60f, 30f }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,size));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,65));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,35));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,80));
            components.Controls.Add(layout);
            layout.Controls.Add(query,0,0);
            var sources = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true };
            var all = new Button { Text = "All", AutoSize = true };
            all.Click += (_,_) => samac.Checked = easy.Checked = snap.Checked = true;
            sources.Controls.AddRange(new Control[]{samac,easy,snap,all});
            layout.Controls.Add(sources,0,1);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            actions.Controls.AddRange(new Control[]{search,cancel});
            layout.Controls.Add(actions,0,2);
            layout.Controls.Add(results,0,3);
            layout.Controls.Add(details,0,4);
            var downloadActions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            downloadActions.Controls.AddRange(new Control[]{fetch,place});
            layout.Controls.Add(downloadActions,0,5);
            layout.Controls.Add(reference,0,6);
            layout.Controls.Add(status,0,7);
            settings.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                Text = "Worker folder: " + WorkerDirectory() + Environment.NewLine +
                    "SnapMagic: dedicated persistent browser profile; Forget sign-in clears local session." + Environment.NewLine +
                    "SamacSys: existing Windows Credential Manager account." + Environment.NewLine +
                    "EasyEDA: search only in this panel." });
            help.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Text = "Select sources and search. Select a SnapMagic hit, then Download selected. Sign in and choose Altium on the provider site. Close the browser after capture. Test placement is an experimental IntLib path check on the active schematic; verify the exact library reference first. No ZIP/LIA import or PCB placement yet." });
            search.Click += async (_,_) => await Run(SearchAsync);
            query.KeyDown += async (_,e) => { if (e.KeyCode == Keys.Enter && pending == null) { e.SuppressKeyPress = true; await Run(SearchAsync); } };
            fetch.Click += async (_,_) => await Run(FetchAsync);
            cancel.Click += (_,_) => pending?.Cancel();
            results.SelectedIndexChanged += (_,_) => { captured = null; reference.Clear(); UpdateSelection(); };
            place.Click += (_,_) => { try { Place(); } catch (Exception ex) { Report(ex.Message); } };
            Disposed += (_,_) => pending?.Cancel();
            Report("Ready. SamacSys is optional while unavailable.");
        }

        private static string WorkerDirectory()
        {
            var location = typeof(LoaderForm).Assembly.Location;
            if (string.IsNullOrEmpty(location)) throw new InvalidOperationException("Cannot resolve host installation path.");
            return Path.Combine(Path.GetDirectoryName(location), "AltiumRLoader.Workers");
        }
        private void Report(string message) { if (!IsDisposed) status.Text = message; }
        private void UpdateSelection()
        {
            if (IsDisposed) return;
            var hit = results.SelectedItem as Hit;
            details.Text = hit == null ? "" : $"{hit.Mpn}\r\n{hit.Manufacturer}\r\n{hit.Description}\r\nPackage: {hit.Package}\r\nECAD: {hit.Ecad?.ToString() ?? "unknown"}; 3D: {hit.Model3d?.ToString() ?? "unknown"}";
            fetch.Enabled = pending == null && hit?.Source == "snap_magic" && hit.Ecad != false;
            place.Enabled = pending == null && captured != null && ReferenceEquals(captured.Hit,hit)
                && Path.GetExtension(captured.Path).Equals(".intlib",StringComparison.OrdinalIgnoreCase);
        }
        private async Task Run(Func<CancellationToken,Task> operation)
        {
            if (pending != null || IsDisposed) return;
            using var cts = new CancellationTokenSource();
            pending = cts;
            search.Enabled = fetch.Enabled = place.Enabled = results.Enabled = false;
            cancel.Enabled = true;
            try { await operation(cts.Token); }
            catch (OperationCanceledException) { Report("Cancelled or worker timed out."); }
            catch (Exception ex) { Report(ex.Message); }
            finally
            {
                pending = null;
                if (!IsDisposed) { search.Enabled = results.Enabled = true; cancel.Enabled = false; UpdateSelection(); }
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
            captured = null; results.Items.Clear(); reference.Clear(); Report("Searching...");
            var r = await RunWorker("altiumrloader-core.exe",new[]{"catalog-search",string.Join(",",sources),text},TimeSpan.FromSeconds(150),token);
            token.ThrowIfCancellationRequested();
            if (IsDisposed) return;
            using var json = JsonDocument.Parse(r.Output);
            var messages = new List<string>();
            foreach (var group in json.RootElement.EnumerateArray())
            {
                string source = Str(group,"source");
                string error = Str(group,"error");
                if (error.Length != 0) { messages.Add(source + ": " + error); continue; }
                int count = 0;
                foreach (var row in group.GetProperty("items").EnumerateArray())
                {
                    if (Str(row,"source") != source) throw new InvalidDataException("Source mismatch.");
                    results.Items.Add(new Hit(source,Str(row,"id"),Str(row,"mpn"),Str(row,"manufacturer"),
                        Str(row,"description"),Str(row,"package"),Flag(row,"ecad"),Flag(row,"model_3d")));
                    count++;
                }
                messages.Add(source + ": " + count);
            }
            Report(string.Join(Environment.NewLine,messages));
            if (results.Items.Count != 0) results.SelectedIndex = 0;
        }
        private static string Segment(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text is "." or ".." || text.Any(c => char.IsControl(c) || c == '/' || c == '\\'))
                throw new InvalidOperationException("Component URL cannot be built from this result.");
            return Uri.EscapeDataString(text);
        }
        private async Task FetchAsync(CancellationToken token)
        {
            if (results.SelectedItem is not Hit hit || hit.Source != "snap_magic" || hit.Ecad == false) return;
            captured = null; reference.Clear();
            string url = $"https://www.snapeda.com/parts/{Segment(hit.Mpn)}/{Segment(hit.Manufacturer)}/view-part/";
            string captureId = Guid.NewGuid().ToString("N");
            Report("Sign in and download Altium on the provider site. Close the browser after capture.");
            var r = await RunWorker(Path.Combine("browser","BrowserProbe.exe"),new[]{url,captureId},TimeSpan.FromMinutes(15),token);
            token.ThrowIfCancellationRequested();
            if (IsDisposed) return;
            if (r.Exit != 0) throw new InvalidOperationException("Browser closed without a successful capture.");
            using var json = JsonDocument.Parse(r.Output.Trim());
            var record = json.RootElement;
            string ext = Str(record,"extension").ToLowerInvariant();
            if (ext is not (".intlib" or ".schlib" or ".pcblib" or ".zip" or ".lia")) throw new InvalidDataException("Unexpected capture extension.");
            string expected = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AltiumRLoader","browser-probe","captures",captureId,"model"+ext));
            string actual = Path.GetFullPath(Str(record,"path"));
            if (!string.Equals(actual,expected,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Capture path mismatch.");
            var file = new FileInfo(actual);
            if (!file.Exists || file.Length <= 0 || file.Length > 64L*1024*1024 || file.Length != record.GetProperty("bytes").GetInt64()
                || (file.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Capture file mismatch.");
            if (!string.Equals(Str(record,"source_filename"),hit.Mpn+ext,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Downloaded filename does not identify the selected MPN; retained in captures, not eligible for placement.");
            // The file is not a trusted library merely because its header matched.
            // Keep the exact hash to detect changes before the explicit placement test.
            string hash = Hash(actual);
            captured = new Capture(hit,actual,hash);
            reference.Text = hit.Mpn;
            Report("Captured " + ext + ", " + file.Length + " bytes. " +
                (ext == ".intlib" ? "Confirm exact LibReference before the placement test." : "Automatic import of this format is not implemented."));
        }
        private static string Hash(string path)
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
        }
        private void Place()
        {
            if (pending != null || placing || captured == null || !ReferenceEquals(captured.Hit,results.SelectedItem)) return;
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
            if (MessageBox.Show("Experimental placement from captured IntLib.\r\nConfirm the selected library and exact symbol reference: " +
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
                view.SetFocus();
                Utils.RunCommand("IntegratedLibrary:PlaceLibraryComponent","LibReference="+name+"|Library="+item.Path,view);
                Report("Placement command returned. Verify the cursor and symbol/footprint in the schematic.");
            }
            finally { placing = false; }
        }
    }
}
