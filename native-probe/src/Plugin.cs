using System;
using System.IO;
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
            AltiumLLProbe.Trace.Write("factory entered; CLR=" + Environment.Version);
            try { return new AltiumLLProbe.ProbeModule(); }
            catch (Exception ex) { AltiumLLProbe.Trace.Write(ex.ToString()); throw; }
        }
    }
}

namespace AltiumLLProbe
{
    internal static class Trace
    {
        internal static void Write(string message)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AltiumLLNativeProbe");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "probe.log"), DateTime.Now.ToString("O") + " " + message + Environment.NewLine);
            }
            catch { /* Diagnostics must never break the host. */ }
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class ProbeModule : ServerModule
    {
        internal const string ModuleName = "AltiumLLNativeProbe";
        private IServerView panel;
        private bool registrationAttempted;
        private bool registered;

        public ProbeModule() : base(ModuleName) { Trace.Write("module created"); }
        protected override IServerDocument NewDocumentInstance(string kind, string filename) { return null; }
        protected override void InitializeCommands()
        {
            ((CommandLauncher)CommandLauncher).RegisterCommand("ShowProbe", ShowProbe, null);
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
        private void ShowProbe(IServerDocumentView view, StringBuilder parameters)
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
                panel = new ProbePanelView();
                AddServerView(panel);
                Trace.Write("server view created");
            }
            return panel;
        }
    }

    public class ProbePanelView : ServerPanelView
    {
        public ProbePanelView() : base(new ProbeForm(), ProbeModule.ModuleName, ProbeModule.ModuleName) { }
    }

    public sealed class ProbeForm : ServerPanelForm
    {
        private readonly TextBox library = new TextBox();
        private readonly TextBox component = new TextBox();
        private readonly TextBox status = new TextBox();
        private bool placing;

        public ProbeForm()
        {
            Text = "Library Loader - Native Probe";
            Width = 360; Height = 460;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 0, AutoScroll = true, Padding = new Padding(10) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Controls.Add(layout);
            Add(layout, new Label { Text = "Altium Library Loader / host probe", AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) });
            Add(layout, new Label { Text = "Phase 1: native integration only", AutoSize = true });
            var read = new Button { Text = "Read active document", AutoSize = true };
            read.Click += delegate { Execute(ReadContext); }; Add(layout, read);
            Add(layout, new Label { Text = "Existing SchLib (test only)", AutoSize = true });
            library.Dock = DockStyle.Top; Add(layout, library);
            var browse = new Button { Text = "Browse...", AutoSize = true };
            browse.Click += delegate { Execute(Browse); }; Add(layout, browse);
            Add(layout, new Label { Text = "Exact symbol / LibReference", AutoSize = true });
            component.Dock = DockStyle.Top; Add(layout, component);
            var place = new Button { Text = "Place test symbol", AutoSize = true };
            place.Click += delegate { Execute(Place); }; Add(layout, place);
            status.Multiline = true; status.ReadOnly = true; status.ScrollBars = ScrollBars.Vertical; status.Height = 120; status.Dock = DockStyle.Top;
            Add(layout, status);
            Report("Panel initialized; CLR " + Environment.Version);
        }
        private static void Add(TableLayoutPanel layout, Control control)
        {
            int row = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(control, 0, row);
        }
        private void Report(string message) { status.Text = message; Trace.Write(message); }
        private void Execute(Action action)
        {
            try { action(); }
            catch (Exception ex) { Report("ERROR: " + ex.Message); Trace.Write(ex.ToString()); }
        }
        private void ReadContext()
        {
            var view = GlobalVars.Client.GetCurrentView();
            var doc = view == null ? null : view.GetOwnerDocument();
            if (doc == null) { Report("No active document"); return; }
            Report("Kind: " + doc.GetKind() + Environment.NewLine + "File: " + doc.GetFileName() + Environment.NewLine + "Closing: " + doc.GetBeingClosed());
        }
        private void Browse()
        {
            using (var dialog = new OpenFileDialog { Filter = "Schematic library (*.SchLib)|*.SchLib", CheckFileExists = true })
                if (dialog.ShowDialog() == DialogResult.OK) library.Text = dialog.FileName;
        }
        private void Place()
        {
            if (placing) return;
            string file = Path.GetFullPath(library.Text.Trim());
            string name = component.Text.Trim();
            if (!File.Exists(file) || !Path.GetExtension(file).Equals(".SchLib", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Select an existing SchLib.");
            if (name.Length == 0 || name.IndexOfAny(new[] {'|', '\r', '\n'}) >= 0 || file.IndexOf('|') >= 0)
                throw new InvalidOperationException("Enter a valid exact LibReference and library path.");
            var view = GlobalVars.Client.GetCurrentView();
            var doc = view == null ? null : view.GetOwnerDocument();
            if (doc == null || doc.GetBeingClosed() || !string.Equals(doc.GetKind(), "SCH", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Activate a test schematic (SchDoc) first.");
            placing = true;
            try
            {
                Report("Requesting placement; click on the schematic, then Esc.");
                view.SetFocus();
                Utils.RunCommand("IntegratedLibrary:PlaceLibraryComponent", "LibReference=" + name + "|Library=" + file, view);
                Report("Placement command returned. Verify on the schematic; this does not prove insertion.");
            }
            finally { placing = false; }
        }
    }
}
