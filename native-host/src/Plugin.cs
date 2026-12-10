// Copyright (C) 2026 lethargicpillow and AltiumRLoader contributors.
// GPL-3.0-only; additional permission under GPLv3 section 7: see LICENSE-NOTICE.md.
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
using AltiumRLoader.Shared;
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


    // Retain CheckBox input/accessibility semantics, paint a consistent
    // high-contrast indicator instead of the native low-contrast glyph.
    internal sealed class SourceCheckBox:CheckBox
    {
        internal bool Dark {get;set;}
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            int size=Math.Max(13,(int)Math.Round(15*DeviceDpi/96.0));
            int y=(Height-size)/2;
            var rect=new Rectangle(1,y,size,size);
            using var border=new Pen(Dark?Color.FromArgb(195,195,195):Color.FromArgb(90,90,90));
            using var fill=new SolidBrush(Checked?Color.FromArgb(58,100,143):Dark?Color.FromArgb(38,38,38):Color.White);
            e.Graphics.FillRectangle(fill,rect);e.Graphics.DrawRectangle(border,rect);
            if(Checked){
                using var mark=new Pen(Color.White,Math.Max(1.7f,DeviceDpi/96f*1.7f));
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLines(mark,new[]{new PointF(rect.Left+size*.22f,rect.Top+size*.50f),new PointF(rect.Left+size*.43f,rect.Top+size*.73f),new PointF(rect.Left+size*.80f,rect.Top+size*.25f)});
            }
            var label=new Rectangle(size+7,0,Math.Max(0,Width-size-7),Height);
            TextRenderer.DrawText(e.Graphics,Text,Font,label,Enabled?ForeColor:SystemColors.GrayText,
                TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,label);
        }
        protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
    }

    internal sealed class PanelActionButton:Button
    {
        internal bool Dark {get;set;}
        internal bool NavigationLayout {get;set;}
        private bool navHover,navPressed;
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);navHover=true;if(NavigationLayout)Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);navHover=false;navPressed=false;if(NavigationLayout)Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);navPressed=e.Button==MouseButtons.Left;if(NavigationLayout)Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);navPressed=false;if(NavigationLayout)Invalidate();}
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);navPressed=false;if(NavigationLayout)Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            if(NavigationLayout){
                PaintNavigation(e.Graphics);
                return;
            }
            base.OnPaint(e);
            if(Enabled||!Dark)return;
            using var fill=new SolidBrush(Color.FromArgb(49,49,49));
            using var border=new Pen(Color.FromArgb(76,76,76));
            e.Graphics.FillRectangle(fill,ClientRectangle);
            if(Width>1&&Height>1)e.Graphics.DrawRectangle(border,0,0,Width-1,Height-1);
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Color.FromArgb(155,155,155),
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        private void PaintNavigation(Graphics g)
        {
            // Fixed shared image and text rectangles, independent of the
            // native Button layout's per-label measurement and image offset.
            int scale(int value)=>Math.Max(1,(int)Math.Round(value*DeviceDpi/96.0));
            Color background=navPressed?ControlPaint.Dark(BackColor,.12f):
                navHover?ControlPaint.Light(BackColor,.08f):BackColor;
            using var fill=new SolidBrush(background);
            g.FillRectangle(fill,ClientRectangle);
            if(Width>1&&Height>1){
                using var border=new Pen(FlatAppearance.BorderColor);
                g.DrawRectangle(border,0,0,Width-1,Height-1);
            }
            int labelHeight=Math.Max(Font.Height+scale(2),scale(15));
            int gap=scale(3);
            int inset=scale(4);
            int iconSize=Math.Max(0,Math.Min(scale(32),Math.Min(Width-2*inset,Height-2*inset-labelHeight-gap)));
            int total=labelHeight+(iconSize>0?iconSize+gap:0);
            int top=Math.Max(0,(Height-total)/2);
            if(Image!=null&&iconSize>0){
                var rect=new Rectangle((Width-iconSize)/2,top,iconSize,iconSize);
                g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(Image,rect);
            }
            int labelTop=top+(iconSize>0?iconSize+gap:0);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(0,labelTop,Width,labelHeight),
                ForeColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|
                TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
            if(Focused&&ShowFocusCues&&Width>8&&Height>8)
                ControlPaint.DrawFocusRectangle(g,new Rectangle(3,3,Width-6,Height-6),ForeColor,background);
        }
    }

    public sealed class LoaderForm : ServerPanelForm
    {
        private readonly TextBox query = new TextBox { BorderStyle=BorderStyle.None, Anchor=AnchorStyles.Left|AnchorStyles.Right };
        private readonly CheckBox samac = new SourceCheckBox { Text = "SamacSys", AutoSize = true, Checked = true };
        private readonly CheckBox easy = new SourceCheckBox { Text = "EasyEDA", AutoSize = true };
        private readonly CheckBox snap = new SourceCheckBox { Text = "SnapMagic", AutoSize = true };
        private readonly Button search = new PanelActionButton { Text = "Search", AutoSize = true };
        private readonly Button fetch = new PanelActionButton { Text = "Download IntLib", AutoSize = true, Enabled = false, Visible=false };
        private readonly Button place = new PanelActionButton { Text = "Add to design", AutoSize = true, Enabled = false };
        private readonly Button cancel = new PanelActionButton { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly DataGridView results = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None, AutoGenerateColumns = false };
        private readonly Label details = new Label { Dock=DockStyle.Fill, AutoEllipsis=true, Padding=new Padding(6), TextAlign=ContentAlignment.TopLeft };
        private string reference="";
        private readonly Label status = new Label { Dock=DockStyle.Fill, AutoEllipsis=true, TextAlign=ContentAlignment.MiddleLeft, Padding=new Padding(4,0,4,0) };
        private readonly ToolTip tips=new ToolTip();
        private readonly List<Button> navButtons=new List<Button>();
        private int currentPage;
        private readonly Label accountStatus=new Label{AutoSize=true,Text="Saved account: not checked"};
        private readonly TableLayoutPanel actionRow=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=3,RowCount=1,Margin=new Padding(3,0,3,6)};
        private readonly TextBox archivePath=new TextBox{Dock=DockStyle.Fill,ReadOnly=true,BorderStyle=BorderStyle.FixedSingle};
        private CancellationTokenSource pending;
        private CapturedLibrary captured;
        private bool placing;
        private bool populating;
        private Hit lastSelection;
        private CancellationTokenSource previewPending;
        private readonly PictureBox[] pictures = new PictureBox[3];
        private readonly Label[] previewStates = new Label[3];
        private readonly Button moreInfo = new PanelActionButton { Text = "More information", AutoSize = true, Enabled = false };
        private readonly ComboBox theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
        private Hit SelectedHit => results.SelectedRows.Count == 1 ? results.SelectedRows[0].Tag as Hit : null;

        private sealed record Hit(string Source, string Id, string Mpn, string Manufacturer, string Description, string Package, bool? Ecad, bool? Model3d, string Image3dUrl)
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
            var shell = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=2, Padding=new Padding(6,6,6,10), Margin=Padding.Empty };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute,Math.Max(64,Font.Height*3+22)));
            Controls.Add(shell);
            var pages = new Panel { Dock = DockStyle.Fill };
            shell.Controls.Add(pages,0,0);
            var components = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var settings = new Panel { Dock = DockStyle.Fill, Visible = false, AutoScroll = true };
            var help = new Panel { Dock = DockStyle.Fill, Visible = false };
            pages.Controls.AddRange(new Control[]{components,settings,help});
            var navigation = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=3, RowCount=1, Margin=Padding.Empty };
            navigation.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var pageList = new[]{components,settings,help};
            for (int i=0;i<3;i++)
            {
                int index=i;
                navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                var button = new PanelActionButton { Text=new[]{"Components","Settings","Help"}[i], NavigationLayout=true, Dock=DockStyle.Fill,
                    AutoSize=false,MinimumSize=Size.Empty,Margin=new Padding(2),Padding=new Padding(0,1,0,1),
                    TextImageRelation=TextImageRelation.ImageAboveText,TextAlign=ContentAlignment.MiddleCenter,ImageAlign=ContentAlignment.MiddleCenter };
                navButtons.Add(button);
                button.Click += async (_,_) => { currentPage=index; for(int j=0;j<3;j++) pageList[j].Visible=j==index; pageList[index].BringToFront(); RefreshNavigation(); if(index==1&&pending==null&&!placing)await Run(CheckAccountAsync); };
                navigation.Controls.Add(button,i,0);
            }
            shell.Controls.Add(navigation,0,1);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, MinimumSize = new Size(0,400), Margin=Padding.Empty };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Math.Max(84,Font.Height*5)));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,144));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,Math.Max(32,Font.Height*2)));
            components.Controls.Add(layout);
            var searchLine = new TableLayoutPanel { Dock=DockStyle.Top, AutoSize=true, ColumnCount=3, RowCount=1, Margin=new Padding(3,3,3,5) };
            int searchHeight=Math.Max(34,Font.Height+16);
            searchLine.RowStyles.Add(new RowStyle(SizeType.Absolute,searchHeight));
            searchLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            searchLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            query.PlaceholderText = "Part number / keywords";
            var searchFrame=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0,0,6,0),BorderStyle=BorderStyle.FixedSingle};
            searchFrame.Controls.Add(query);
            void AlignQuery(){
                query.SetBounds(8,Math.Max(0,(searchFrame.ClientSize.Height-query.PreferredHeight)/2),Math.Max(1,searchFrame.ClientSize.Width-16),query.PreferredHeight);
            }
            searchFrame.Resize+=(_,_)=>AlignQuery();
            query.FontChanged+=(_,_)=>AlignQuery();
            searchFrame.Click+=(_,_)=>query.Focus();
            foreach(var button in new[]{search,cancel}){
                button.AutoSize=false;button.Dock=DockStyle.Fill;button.MinimumSize=new Size(76,0);button.Width=76;button.Margin=new Padding(0,0,6,0);
            }
            cancel.Margin=Padding.Empty;
            searchLine.Controls.Add(searchFrame,0,0);searchLine.Controls.Add(search,1,0);searchLine.Controls.Add(cancel,2,0);
            AlignQuery();
            layout.Controls.Add(searchLine,0,0);
            var sources = new FlowLayoutPanel { Dock=DockStyle.Top, AutoSize=true, WrapContents=true, Margin=new Padding(3,0,3,6),Padding=Padding.Empty };
            var all = new PanelActionButton { Text="All", AutoSize=false, Size=new Size(62,Math.Max(30,Font.Height+12)),Margin=new Padding(4,0,0,0) };
            foreach(var box in new[]{samac,easy,snap}){box.AutoSize=false;box.Size=new Size(TextRenderer.MeasureText(box.Text,Font).Width+30,all.Height);box.Margin=new Padding(0,0,8,0);}
            all.Click += (_,_) => samac.Checked = easy.Checked = snap.Checked = true;
            sources.Controls.AddRange(new Control[]{samac,easy,snap,all});
            layout.Controls.Add(sources,0,1);
            layout.Controls.Add(new Label { Text="RESULTS",AutoSize=true,Margin=new Padding(3,0,3,4) },0,2);
            foreach (var column in new[]{("MPN",34f),("Manufacturer",29f),("Source",23f),("ECAD",14f),("3D",12f)})
                results.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = column.Item1, FillWeight = column.Item2, MinimumWidth = 34, SortMode = DataGridViewColumnSortMode.NotSortable });
            results.RowTemplate.Height = Math.Max(24,Font.Height+8);
            results.Margin=new Padding(3,0,3,6);
            results.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.Single;
            results.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            layout.Controls.Add(results,0,3);
            int actionHeight=Math.Max(34,Font.Height+16);
            actionRow.RowStyles.Add(new RowStyle(SizeType.Absolute,actionHeight));
            for(int i=0;i<3;i++)actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            moreInfo.Text="Details";fetch.Text="Download";
            var actionButtons=new[]{moreInfo,fetch,place};
            for(int i=0;i<3;i++){
                var button=actionButtons[i];button.AutoSize=false;button.Dock=DockStyle.Fill;
                button.MinimumSize=Size.Empty;button.Padding=Padding.Empty;button.Margin=new Padding(0,0,i==2?0:4,0);
                actionRow.Controls.Add(button,i,0);
            }
            layout.Controls.Add(actionRow,0,4);
            layout.Controls.Add(details,0,5);
            var previews = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
            var titles = new[]{"Symbol","Footprint","3D model"};
            for (int i=0;i<3;i++)
            {
                int index=i;
                previews.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
                var tile = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(3), CellBorderStyle = TableLayoutPanelCellBorderStyle.None };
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
            void ResizePreviewRow() { layout.RowStyles[6].Height=Math.Max(96,Math.Min(224,Math.Min(Math.Max(96,components.ClientSize.Height/3),(layout.ClientSize.Width-24)/3+Font.Height*2+10))); }
            layout.SizeChanged += (_,_) => ResizePreviewRow();
            ResizePreviewRow();
            layout.Controls.Add(status,0,7);
            var settingsLayout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
            settings.Controls.Add(settingsLayout);
            settingsLayout.Padding=new Padding(8);
            settingsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            settingsLayout.Controls.Add(new Label { Text="Appearance",AutoSize=true,Font=new Font(Font,FontStyle.Bold) });
            theme.Items.AddRange(new object[]{"Dark","Light","System"});
            theme.SelectedIndex=ReadTheme();
            var themeChoices=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,WrapContents=true};
            for(int i=0;i<3;i++){
                int index=i;
                var option=new RadioButton {Text=new[]{"Dark","Light","System"}[i],AutoSize=true,Checked=theme.SelectedIndex==i};
                option.CheckedChanged+=(_,_)=>{if(option.Checked)theme.SelectedIndex=index;};
                themeChoices.Controls.Add(option);
            }
            settingsLayout.Controls.Add(themeChoices);
            settingsLayout.Controls.Add(new Label{Text="Network",AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,14,3,3)});
            NetworkSettings savedNetwork;
            bool networkInvalid=false;
            try{savedNetwork=NetworkSettings.Load();}
            catch{savedNetwork=new NetworkSettings("system","");networkInvalid=true;}
            var proxyModes=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=new Padding(0,0,0,3)};
            var systemProxy=new RadioButton{Text="System",AutoSize=true,Checked=savedNetwork.Mode=="system"};
            var directProxy=new RadioButton{Text="Direct",AutoSize=true,Checked=savedNetwork.Mode=="direct"};
            var manualProxy=new RadioButton{Text="Manual",AutoSize=true,Checked=savedNetwork.Mode=="manual"};
            proxyModes.Controls.AddRange(new Control[]{systemProxy,directProxy,manualProxy});
            settingsLayout.Controls.Add(proxyModes);
            var proxyAddress=new TextBox{Dock=DockStyle.Top,BorderStyle=BorderStyle.FixedSingle,MaxLength=512,
                Text=savedNetwork.Proxy,PlaceholderText="http://127.0.0.1:7890 or socks5://127.0.0.1:1080",Enabled=manualProxy.Checked};
            settingsLayout.Controls.Add(proxyAddress);
            var networkStatus=new Label{AutoSize=true,MaximumSize=new Size(350,0),Text=networkInvalid?"Network settings invalid. Choose mode and Save.":"Saved: "+savedNetwork.Mode};
            settingsLayout.Controls.Add(networkStatus);
            var networkButtons=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=1,Margin=new Padding(3,0,3,3)};
            networkButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            networkButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            networkButtons.RowStyles.Add(new RowStyle(SizeType.Absolute,actionHeight));
            var saveNetwork=new PanelActionButton{Text="Save",Dock=DockStyle.Fill,Margin=new Padding(0,0,4,0)};
            var checkNetwork=new PanelActionButton{Text="Test connection",Dock=DockStyle.Fill,Margin=Padding.Empty};
            networkButtons.Controls.Add(saveNetwork,0,0);networkButtons.Controls.Add(checkNetwork,1,0);
            settingsLayout.Controls.Add(networkButtons);
            void NetworkChanged(){
                proxyAddress.Enabled=manualProxy.Checked;
                networkStatus.Text="Unsaved network settings";
                checkNetwork.Enabled=false;
            }
            foreach(var mode in new[]{systemProxy,directProxy,manualProxy})mode.CheckedChanged+=(_,_)=>NetworkChanged();
            proxyAddress.TextChanged+=(_,_)=>NetworkChanged();
            checkNetwork.Enabled=!networkInvalid;
            saveNetwork.Click+=(_,_)=>{
                if(pending!=null||placing){networkStatus.Text="Wait for the current operation or cancel it first.";return;}
                try{
                    string mode=manualProxy.Checked?"manual":directProxy.Checked?"direct":"system";
                    var config=new NetworkSettings(mode,mode=="manual"?proxyAddress.Text.Trim():"");
                    config.Save();
                    networkStatus.Text="Saved: "+mode;
                    checkNetwork.Enabled=true;
                    StartPreviews();
                }catch{networkStatus.Text="Invalid address or settings could not be saved.";checkNetwork.Enabled=false;}
            };
            checkNetwork.Click+=async(_,_)=>await Run(async token=>{
                networkStatus.Text="Testing public SamacSys endpoint...";
                var result=await RunWorker("altiumrloader-core.exe",new[]{"network-check"},TimeSpan.FromSeconds(75),token);
                token.ThrowIfCancellationRequested();
                if(IsDisposed)return;
                networkStatus.Text=result.Exit==0?"Connection OK (SamacSys preview)":"Connection failed. Check proxy and network.";
                Report(networkStatus.Text);
            });
            settingsLayout.Controls.Add(new Label {Text="SamacSys account",AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,14,3,3)});
            settingsLayout.Controls.Add(accountStatus);
            var accountActions=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=3,RowCount=1};
            accountActions.RowStyles.Add(new RowStyle(SizeType.Absolute,actionHeight));
            var signIn=new PanelActionButton{Text="Sign in",Dock=DockStyle.Fill,Margin=new Padding(0,0,4,0)};
            var signOut=new PanelActionButton{Text="Sign out",Dock=DockStyle.Fill,Margin=new Padding(0,0,4,0)};
            var checkAccount=new PanelActionButton{Text="Check",Dock=DockStyle.Fill,Margin=Padding.Empty};
            tips.SetToolTip(checkAccount,"Verify the saved account with SamacSys over the current network connection.");
            for(int i=0;i<3;i++)accountActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            accountActions.Controls.Add(signIn,0,0);accountActions.Controls.Add(signOut,1,0);accountActions.Controls.Add(checkAccount,2,0);
            signIn.Click+=async(_,_)=>await Run(SignInAsync);
            signOut.Click+=async(_,_)=>await Run(SignOutAsync);
            checkAccount.Click+=async(_,_)=>{
                if(pending!=null||placing){accountStatus.Text="Another operation is in progress. Try again after it completes.";return;}
                signIn.Enabled=signOut.Enabled=checkAccount.Enabled=false;
                try{await Run(VerifyAccountAsync);}
                finally{if(!IsDisposed)signIn.Enabled=signOut.Enabled=checkAccount.Enabled=true;}
            };
            settingsLayout.Controls.Add(accountActions);
            settingsLayout.Controls.Add(new Label{Text="SnapMagic",AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,14,3,3)});
            settingsLayout.Controls.Add(new Label{Text="Manage sign-in and saved passwords in the download browser.",AutoSize=true,MaximumSize=new Size(350,0)});
            settingsLayout.Controls.Add(new Label{Text="EasyEDA / LCSC: catalog search only.",AutoSize=true,MaximumSize=new Size(350,0)});
            settingsLayout.Controls.Add(new Label{Text="SamacSys archive",AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,14,3,3)});
            archivePath.Text=ReadArchiveRoot();
            settingsLayout.Controls.Add(archivePath);
            var archiveActions=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=2,RowCount=1};
            archiveActions.RowStyles.Add(new RowStyle(SizeType.Absolute,actionHeight));
            archiveActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));archiveActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            var changeArchive=new PanelActionButton{Text="Change folder",Dock=DockStyle.Fill,Margin=new Padding(0,0,4,0)};
            var openArchive=new PanelActionButton{Text="Open archive",Dock=DockStyle.Fill,Margin=Padding.Empty};
            changeArchive.Click+=(_,_)=>{
                if(pending!=null||placing)return;
                using var dialog=new FolderBrowserDialog{SelectedPath=archivePath.Text,Description="Select permanent SamacSys component archive"};
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    string dir=Path.GetFullPath(dialog.SelectedPath);
                    Directory.CreateDirectory(dir);
                    Directory.CreateDirectory(Path.GetDirectoryName(ArchiveSetting));
                    File.WriteAllText(ArchiveSetting,dir);
                    archivePath.Text=dir;
                }catch(Exception ex){MessageBox.Show(this,ex.Message,"Archive");}
            };
            openArchive.Click+=(_,_)=>{try{Directory.CreateDirectory(archivePath.Text);OpenExternal(archivePath.Text);}catch(Exception ex){MessageBox.Show(this,ex.Message,"Archive");}};
            archiveActions.Controls.Add(changeArchive,0,0);archiveActions.Controls.Add(openArchive,1,0);
            settingsLayout.Controls.Add(archiveActions);
            var helpLayout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(8)};
            helpLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            helpLayout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            helpLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            help.Controls.Add(helpLayout);
            helpLayout.Controls.Add(new Label{Text="AltiumRLoader",AutoSize=true,Font=new Font(Font,FontStyle.Bold)},0,0);
            helpLayout.Controls.Add(new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,
                Text=HelpText+"\r\n\r\nBUILD\r\n"+BuildIdentity.Revision+"\r\n"+BuildIdentity.Assembly.Location},0,1);
            var helpLinks=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,WrapContents=true};
            var docs=new PanelActionButton{Text="Project README",AutoSize=true,MinimumSize=new Size(0,actionHeight)};
            docs.Click+=(_,_)=>OpenExternal("https://github.com/lethargicpillow/AltiumRLoader");
            var log=new PanelActionButton{Text="Open log",AutoSize=true,MinimumSize=new Size(0,actionHeight)};
            log.Click+=(_,_)=>OpenExternal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AltiumRLoader","host.log"));
            helpLinks.Controls.AddRange(new Control[]{docs,log});
            helpLayout.Controls.Add(helpLinks,0,2);
            theme.SelectedIndexChanged += (_,_) => { ApplyTheme(this); RefreshNavigation(); SaveTheme(); };
            ApplyTheme(this); RefreshNavigation();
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
            place.Click += async (_,_) => { if(SelectedHit?.Source=="samac_sys") await Run(ImportSamacAsync); else { try { Place(); } catch (Exception ex) { Trace.Write("Placement failed: "+ex.GetType().Name+"; "+ex.Message); Report(ex.Message); } } };
            Disposed += (_,_) => { pending?.Cancel(); previewPending?.Cancel(); foreach(var p in pictures) { if(p!=null) p.Image?.Dispose(); } foreach(var n in navButtons)n.Image?.Dispose(); tips.Dispose(); theme.Dispose(); };
            Trace.Write("ALL-style panel constructed; " + BuildIdentity.Description);
            UpdateSelection();
            Report("Ready");
        }

        private static string WorkerDirectory()
        {
            var location = typeof(LoaderForm).Assembly.Location;
            if (string.IsNullOrEmpty(location)) throw new InvalidOperationException("Cannot resolve host installation path.");
            return Path.Combine(Path.GetDirectoryName(location), "AltiumRLoader.Workers");
        }
        private void Report(string message) { if (!IsDisposed) { status.Text=message.Replace("\r"," ").Replace("\n"," | "); tips.SetToolTip(status,message); } }
        private void SelectionChanged()
        {
            var hit = SelectedHit;
            if (!ReferenceEquals(hit,lastSelection))
            {
                lastSelection = hit;
                if (captured != null && !ReferenceEquals(captured.Hit,hit)) { captured=null; reference=""; }
                StartPreviews();
            }
            UpdateSelection();
        }
        private void UpdateSelection()
        {
            if (IsDisposed) return;
            var hit = SelectedHit;
            details.Text = hit == null ? "" : $"{hit.Mpn}\r\n{hit.Manufacturer}\r\n{hit.Description}\r\nPackage: {hit.Package}\r\nECAD: {hit.Ecad?.ToString() ?? "unknown"}; 3D: {hit.Model3d?.ToString() ?? "unknown"}";
            if(hit==null)details.Text="Select a component to view its description.";
            tips.SetToolTip(details,details.Text);
            bool isSnap=hit?.Source=="snap_magic";
            moreInfo.Visible=isSnap;moreInfo.Enabled=isSnap;
            actionRow.ColumnStyles[0].Width=isSnap?33.333f:0;
            actionRow.ColumnStyles[1].Width=isSnap?33.333f:0;
            actionRow.ColumnStyles[2].Width=isSnap?33.334f:100;
            fetch.Visible=hit?.Source=="snap_magic";
            fetch.Enabled = pending == null && hit?.Source == "snap_magic" && hit.Ecad != false;
            place.Enabled = pending == null && !placing && ((hit?.Source=="samac_sys" && hit.Ecad==true)
                || (captured != null && ReferenceEquals(captured.Hit,hit)
                && Path.GetExtension(captured.Path).Equals(".intlib",StringComparison.OrdinalIgnoreCase)));
            if(hit?.Source=="easy_eda")tips.SetToolTip(place,"EasyEDA import is not implemented.");
            else tips.SetToolTip(place,"Download and place the selected SamacSys component, or place a captured SnapMagic IntLib.");
        }
        private async Task Run(Func<CancellationToken,Task> operation)
        {
            if (pending != null || placing || IsDisposed) return;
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
                    if (before != null && SelectedHit == null)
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
        private static async Task<(int Exit,string Output)> RunWorker(string relative, IEnumerable<string> args, TimeSpan timeout, CancellationToken token,string stdin=null)
        {
            string path = Path.Combine(WorkerDirectory(),relative);
            if (!File.Exists(path)) throw new InvalidOperationException("Worker is missing: " + relative);
            var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput=stdin!=null, WorkingDirectory = Path.GetDirectoryName(path),
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            if(stdin!=null)info.StandardInputEncoding=new UTF8Encoding(false);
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
                if(stdin!=null){
                    try{await process.StandardInput.WriteAsync(stdin.AsMemory(),deadline.Token);await process.StandardInput.FlushAsync(deadline.Token);}
                    finally{process.StandardInput.Close();}
                }
                await process.WaitForExitAsync(deadline.Token);
                await Task.WhenAll(output,errors).WaitAsync(deadline.Token);
            }
            catch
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
            captured = null; lastSelection = null; populating=true; try { results.Rows.Clear(); } finally { populating=false; } reference=""; UpdateSelection(); StartPreviews(); Report("Searching...");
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
                        Str(row,"description"),Str(row,"package"),Flag(row,"ecad"),Flag(row,"model_3d"),Str(row,"image_3d_url"));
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
            if(ReferenceEquals(control,details)||ReferenceEquals(control,status))control.BackColor=field;
            if(control is RadioButton radio){radio.UseVisualStyleBackColor=false;radio.FlatStyle=FlatStyle.Flat;}
            if(control is Button button)
            {
                button.FlatStyle=FlatStyle.Flat; button.UseVisualStyleBackColor=false;
                button.FlatAppearance.BorderColor=dark?Color.FromArgb(90,90,90):SystemColors.ControlDark;
                button.BackColor=ReferenceEquals(button,place)?accent:dark?Color.FromArgb(68,68,68):bg;
                if(ReferenceEquals(button,place)) button.ForeColor=Color.White;
                if(button is PanelActionButton styled)styled.Dark=dark;
            }
            if(control is SourceCheckBox sourceCheck){sourceCheck.Dark=dark;sourceCheck.Invalidate();}
            else if(control is CheckBox check) { check.UseVisualStyleBackColor=false; check.FlatStyle=FlatStyle.Flat; }
            if(control is Panel panel && panel.Controls.Contains(query))panel.BackColor=field;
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
        private void OpenExternal(string target){
            try{Process.Start(new ProcessStartInfo(target){UseShellExecute=true});}
            catch(Exception ex){MessageBox.Show(this,ex.Message,"AltiumRLoader");}
        }
        private void RefreshNavigation(){
            for(int i=0;i<navButtons.Count;i++){
                var b=navButtons[i];var old=b.Image;
                b.BackColor=i==currentPage?Color.FromArgb(58,100,143):theme.SelectedIndex==0?Color.FromArgb(68,68,68):SystemColors.Control;
                b.ForeColor=i==currentPage?Color.White:ForeColor;
                b.Image=NavigationIcon(i,b.ForeColor);
                old?.Dispose();
            }
        }
        private static Bitmap NavigationIcon(int index,Color color){
            var bitmap=new Bitmap(32,32);
            using var g=Graphics.FromImage(bitmap);
            g.ScaleTransform(32f/26f,32f/26f);
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen=new Pen(color,1.8f);pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
            if(index==0){
                g.DrawRectangle(pen,7,5,12,16);
                for(int y=8;y<=18;y+=5){g.DrawLine(pen,3,y,7,y);g.DrawLine(pen,19,y,23,y);}
                g.DrawLine(pen,11,5,11,8);
            }else if(index==1){
                g.DrawEllipse(pen,5,5,16,16);g.DrawEllipse(pen,10,10,6,6);
                for(int i=0;i<8;i++){double a=i*Math.PI/4;g.DrawLine(pen,(float)(13+8*Math.Cos(a)),(float)(13+8*Math.Sin(a)),(float)(13+11*Math.Cos(a)),(float)(13+11*Math.Sin(a)));}
            }else{
                // Match the gear's 22-unit outer diameter and center the
                // question mark optically; the old arc ended at the right
                // edge, leaving a disconnected vertical stroke.
                g.DrawEllipse(pen,2,2,22,22);
                using var question=new System.Drawing.Drawing2D.GraphicsPath();
                question.AddBezier(9,10,9,5.5f,17,5.5f,17,10);
                question.AddBezier(17,10,17,13,13,13,13,15.8f);
                g.DrawPath(pen,question);
                using var dot=new SolidBrush(color);
                g.FillEllipse(dot,11.9f,18.3f,2.2f,2.2f);
            }
            return bitmap;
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
                var r=await RunWorker("altiumrloader-core.exe",new[]{"catalog-preview",hit.Source,hit.Id,hit.Mpn,hit.Manufacturer,hit.Image3dUrl??""},TimeSpan.FromSeconds(75),cts.Token);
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
            captured = null; reference="";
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
            reference=hit.Mpn;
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


        private const string HelpText=
            "ALTIUMRLOADER 1.0\r\n\r\n"+
            "GET STARTED\r\n"+
            "1. Sign in to SamacSys in Settings (your existing account is reused).\r\n"+
            "2. Activate a saved SchDoc in a PCB project.\r\n"+
            "3. Select a provider and search by part number or keywords.\r\n"+
            "4. Select a result; inspect symbol, footprint and 3D previews.\r\n"+
            "5. Click Add to design and place the symbol on the schematic.\r\n"+
            "6. Run ECO, inspect pin mapping, layers and 3D alignment, then save.\r\n\r\n"+
            "SAMACSYS\r\n"+
            "Primary source. CB and any declared STEP are downloaded and validated. The SDK creates native SchLib/PcbLib in the project Libraries folder and attaches them. The original source data is retained in the configurable archive. No independent STEP download if the CB has no STEP assignment. If a declared STEP fails to download, import stops.\r\n\r\n"+
            "SNAPMAGIC\r\n"+
            "Reserve source. Select a result and click Download. Sign in if needed and download Altium IntLib using the provider browser. The browser closes after capture; click Add to design. ZIP/LIA and separate library downloads are not imported. Some supplier previews are damaged or unavailable; missing embedded STEP is not added separately.\r\n\r\n"+
            "EASYEDA / LCSC\r\nCatalog search only. Import is not supported in this release.\r\n\r\n"+
            "NETWORK\r\nSystem uses Windows static proxy/environment discovery in Rust and normal Windows proxy in WebView2. Direct bypasses application proxies. Manual accepts http://host:port or socks5://host:port; no proxy credentials. SOCKS5 resolves DNS through the proxy. Rust does not guarantee PAC/WPAD or integrated proxy authentication; use Manual when needed. Save applies to new requests and browser sessions. Test connection checks a public SamacSys preview without account credentials.\r\n\r\n"+
            "ARCHIVE AND SECURITY\r\n"+
            "SamacSys sources are content-addressed. Search and acquisition still require a network connection; offline catalog search is not implemented. Account credentials stay in Windows Credential Manager, SnapMagic sign-in stays in its dedicated WebView2 profile. Sign out removes the saved SamacSys credential. Forget sign-in in the browser clears that profile. Uninstall preserves user data and project libraries.\r\n\r\n"+
            "TROUBLESHOOTING\r\n"+
            "Check your saved account, network and active schematic. Cancel stops the worker; synchronous SDK creation cannot be interrupted. If import fails, consult the status tooltip and Open log. Do not treat a preview or a provider availability flag as proof of electrical or mechanical correctness.";
        private async Task CheckAccountAsync(CancellationToken token){
            var r=await RunWorker("altiumrloader-core.exe",new[]{"samacsys-account-status"},TimeSpan.FromSeconds(20),token);
            token.ThrowIfCancellationRequested();
            if(IsDisposed)return;
            if(r.Exit!=0){accountStatus.Text="Saved account: unavailable";throw new InvalidOperationException("Credential Manager unavailable.");}
            using var json=JsonDocument.Parse(r.Output);
            accountStatus.Text=json.RootElement.GetProperty("saved").GetBoolean()?"Saved account: present":"Saved account: not configured";
            Report(accountStatus.Text);
        }
        private async Task VerifyAccountAsync(CancellationToken token){
            accountStatus.Text="Checking account with SamacSys...";
            try{
                var result=await RunWorker("altiumrloader-core.exe",new[]{"samacsys-account-check"},TimeSpan.FromSeconds(80),token);
                token.ThrowIfCancellationRequested();
                if(IsDisposed)return;
                if(result.Exit!=0)throw new InvalidOperationException("Account check worker failed.");
                using var json=JsonDocument.Parse(result.Output);
                string message=json.RootElement.GetProperty("state").GetString() switch{
                    "authenticated"=>"Account verified: sign-in successful.",
                    "rejected"=>"Account rejected by SamacSys. Sign in again.",
                    "not_configured"=>"No saved account. Sign in first.",
                    "vault_unavailable"=>"Windows Credential Manager unavailable.",
                    "connection_failed"=>"Account not verified: network or service error.",
                    _=>throw new InvalidDataException("Unexpected account check response.")
                };
                accountStatus.Text=message+" ("+DateTime.Now.ToString("HH:mm:ss")+")";
                Report(message);
            }catch(OperationCanceledException){
                if(!IsDisposed)accountStatus.Text="Account check cancelled or timed out.";
                throw;
            }catch{
                if(!IsDisposed)accountStatus.Text="Account check failed.";
                throw;
            }
        }
        private async Task SignInAsync(CancellationToken token){
            using var dialog=new Form{Text="SamacSys sign in",ClientSize=new Size(360,190),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
            var form=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,Padding=new Padding(12),AutoScroll=true};
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            var email=new TextBox{Dock=DockStyle.Top,MaxLength=320};
            var password=new TextBox{Dock=DockStyle.Top,UseSystemPasswordChar=true,MaxLength=4096};
            var ok=new PanelActionButton{Text="Sign in and remember",AutoSize=true,DialogResult=DialogResult.OK,MinimumSize=new Size(0,34)};
            var cancelLogin=new PanelActionButton{Text="Cancel",AutoSize=true,DialogResult=DialogResult.Cancel,MinimumSize=new Size(0,34)};
            var actions=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true};
            actions.Controls.AddRange(new Control[]{ok,cancelLogin});
            form.Controls.Add(new Label{Text="Email",AutoSize=true});form.Controls.Add(email);
            form.Controls.Add(new Label{Text="Password",AutoSize=true});form.Controls.Add(password);
            form.Controls.Add(actions);dialog.Controls.Add(form);
            dialog.AcceptButton=ok;dialog.CancelButton=cancelLogin;ApplyTheme(dialog);
            if(dialog.ShowDialog(this)!=DialogResult.OK){password.Clear();return;}
            if(string.IsNullOrWhiteSpace(email.Text)||string.IsNullOrEmpty(password.Text)){password.Clear();throw new InvalidOperationException("Enter email and password.");}
            string input=JsonSerializer.Serialize(new{email=email.Text.Trim(),password=password.Text});
            password.Clear();
            accountStatus.Text="Signing in...";
            try{
                var result=await RunWorker("altiumrloader-core.exe",new[]{"samacsys-login-stdin"},TimeSpan.FromSeconds(80),token,input);
                token.ThrowIfCancellationRequested();
                if(result.Exit!=0){accountStatus.Text="Sign-in failed";throw new InvalidOperationException("SamacSys sign-in failed. Check account and network.");}
            }finally{input=null;}
            if(!IsDisposed){
                accountStatus.Text="Account verified and saved ("+DateTime.Now.ToString("HH:mm:ss")+").";
                Report("SamacSys sign-in successful.");
            }
        }
        private async Task SignOutAsync(CancellationToken token){
            if(MessageBox.Show(this,"Remove the saved SamacSys credential from Windows Credential Manager?","SamacSys",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
            var r=await RunWorker("altiumrloader-core.exe",new[]{"logout"},TimeSpan.FromSeconds(20),token);
            if(r.Exit!=0)throw new InvalidOperationException("Could not remove saved account.");
            await CheckAccountAsync(token);
        }

        private static string ArchiveSetting=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AltiumRLoader","archive-path.txt");
        private static string ReadArchiveRoot(){
            try{
                if(File.Exists(ArchiveSetting)){
                    string p=File.ReadAllText(ArchiveSetting).Trim();
                    if(Path.IsPathFullyQualified(p))return p;
                }
            }catch{}
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AltiumRLoader","Archive");
        }

        private sealed record ImportTarget(string Document,string Project);
        private static ImportTarget ActiveImportTarget(){
            var view=GlobalVars.Client.GetCurrentView();var doc=view?.GetOwnerDocument();
            if(doc==null||doc.GetBeingClosed()||!string.Equals(doc.GetKind(),"SCH",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Activate a saved schematic in a PCB project.");
            string document=doc.GetFileName();
            var project=GlobalVars.DXPWorkSpace?.DM_GetDocumentFromPath(document)?.DM_Project();
            string path=project?.DM_ProjectFullPath();
            if(!File.Exists(document)||!File.Exists(path)||!string.Equals(Path.GetExtension(path),".PrjPcb",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Save the schematic and PCB project first.");
            return new ImportTarget(document,path);
        }
        private static IDXPProject RequireImportTarget(ImportTarget target){
            var current=ActiveImportTarget();
            if(!string.Equals(current.Document,target.Document,StringComparison.OrdinalIgnoreCase)||!string.Equals(current.Project,target.Project,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Active schematic or project changed. No placement performed.");
            return GlobalVars.DXPWorkSpace.DM_GetDocumentFromPath(target.Document).DM_Project();
        }
        private static bool MemberExists(IDXPProject project,string path){
            bool found=false;
            for(int i=0;i<project.DM_LogicalDocumentCount();i++){
                var member=project.DM_LogicalDocuments(i);if(member==null)continue;
                string other=member.DM_FullPath();
                if(string.Equals(other,path,StringComparison.OrdinalIgnoreCase))found=true;
                else if(string.Equals(Path.GetFileName(other),Path.GetFileName(path),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Different project library already uses "+Path.GetFileName(path));
            }
            return found;
        }
        private static void AttachSource(IDXPProject project,string path){
            if(MemberExists(project,path))return;
            project.DM_AddSourceDocument(path);
            if(!MemberExists(project,path))
                throw new InvalidOperationException("Project membership not confirmed: "+Path.GetFileName(path));
        }
        private static string SourceDigest(string dir){
            var cb=Path.Combine(dir,"model.cb");var json=Path.Combine(dir,"model.json");var step=Path.Combine(dir,"model.step");
            if(!File.Exists(cb)||!File.Exists(json))throw new InvalidDataException("Incomplete SamacSys acquisition.");
            foreach(var path in new[]{cb,json,step})if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Unexpected redirected archive file.");
            // Include the parser output: a future schema change cannot reuse
            // an older incompatible intermediate representation.
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(Hash(cb)+Hash(json)+(File.Exists(step)?Hash(step):"-"))));
        }
        private async Task ImportSamacAsync(CancellationToken token){
            var hit=SelectedHit;
            if(hit?.Source!="samac_sys"||hit.Ecad!=true)return;
            var target=ActiveImportTarget();
            if(string.IsNullOrWhiteSpace(hit.Id)||hit.Id.Length>20||!hit.Id.All(c=>c>='0'&&c<='9'))
                throw new InvalidDataException("Invalid SamacSys ID.");
            string root=Path.Combine(archivePath.Text,"SamacSys",hit.Id);
            Directory.CreateDirectory(root);
            string staging=Path.Combine(root,"incoming-"+Guid.NewGuid().ToString("N"));
            Report("SamacSys: downloading CB and declared STEP...");
            var result=await RunWorker("altiumrloader-core.exe",new[]{"samacsys-import",hit.Id,staging},TimeSpan.FromMinutes(3),token);
            token.ThrowIfCancellationRequested();
            if(IsDisposed)return;
            if(result.Exit!=0)throw new InvalidOperationException("SamacSys acquisition failed (account, network, CB or STEP).");
            using(var reply=JsonDocument.Parse(result.Output)){
                if(!reply.RootElement.GetProperty("ok").GetBoolean()||
                    reply.RootElement.GetProperty("step").GetBoolean()!=File.Exists(Path.Combine(staging,"model.step")))
                    throw new InvalidDataException("Incomplete SamacSys worker response.");
            }
            string digest=SourceDigest(staging);
            string archived=Path.Combine(root,digest);
            if(Directory.Exists(archived)){
                if(SourceDigest(archived)!=digest)throw new InvalidDataException("Archive differs from download; not overwritten.");
                // Only remove files from this operation's unique incoming dir.
                foreach(var name in new[]{"model.cb","model.json","model.step"})File.Delete(Path.Combine(staging,name));
                Directory.Delete(staging,false);
            }else Directory.Move(staging,archived);

            var project=RequireImportTarget(target);
            // Converter revision is part of the project output key. Source
            // archive remains content-addressed independently of the SDK build.
            string revision=BuildIdentity.Revision;
            string key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(digest+"|"+revision)));
            string stem="SamacSys_"+hit.Id+"_"+key.Substring(0,16);
            string destination=Path.Combine(Path.GetDirectoryName(target.Project),"Libraries","AltiumRLoader","SamacSys",stem);
            string pcbPath=Path.Combine(destination,stem+".PcbLib"),schPath=Path.Combine(destination,stem+".SchLib");
            string manifest=Path.Combine(destination,"verified.json");
            if(pcbPath.Contains('|')||schPath.Contains('|'))throw new InvalidOperationException("Project library path contains a command separator.");
            MemberExists(project,pcbPath);MemberExists(project,schPath);
            string symbol;
            token.ThrowIfCancellationRequested();
            if(Directory.Exists(destination)){
                if(!File.Exists(manifest))throw new IOException("Incomplete prior library at "+destination+"; inspect or move it before retry.");
                using var saved=JsonDocument.Parse(File.ReadAllText(manifest));
                var entry=saved.RootElement;
                if(Str(entry,"source")!=digest||Str(entry,"revision")!=revision||Str(entry,"pcb")!=Hash(pcbPath)||Str(entry,"sch")!=Hash(schPath))
                    throw new InvalidDataException("Project library changed; no overwrite performed.");
                symbol=Str(entry,"symbol");
                if(!CbSdkImport.MatchesSamacSymbol(symbol,hit.Mpn))throw new InvalidDataException($"Saved symbol mismatch: expected={hit.Mpn}; received={symbol}; PartID={hit.Id}");
            }else{
                Report("SamacSys: creating native SchLib / PcbLib...");
                cancel.Enabled=false;placing=true;
                try{
                    symbol=CbSdkImport.ImportForProject(Path.Combine(archived,"model.json"),destination,stem,hit.Mpn,hit.Id);
                    File.WriteAllText(manifest,JsonSerializer.Serialize(new{source=digest,revision,pcb=Hash(pcbPath),sch=Hash(schPath),symbol}));
                }finally{placing=false;}
            }
            if(IsDisposed)return;
            token.ThrowIfCancellationRequested();
            project=RequireImportTarget(target);
            if(string.IsNullOrEmpty(symbol)||symbol.IndexOfAny(new[]{'|','=','\r','\n'})>=0)throw new InvalidDataException("Invalid placement reference.");
            placing=true;
            try{
                AttachSource(project,pcbPath);AttachSource(project,schPath);
                RequireImportTarget(target);
                var view=GlobalVars.Client.GetCurrentView();
                view.SetFocus();
                Utils.RunCommand("IntegratedLibrary:PlaceLibraryComponent","LibReference="+symbol+"|Library="+schPath,view);
                Trace.Write("SamacSys placement requested: "+hit.Id+"; "+schPath);
                Report("SamacSys: libraries attached. Place component and verify ECO.");
            }finally{placing=false;}
        }

        private void Place()
        {
            if (pending != null || placing || captured == null || !ReferenceEquals(captured.Hit,SelectedHit)) return;
            var item = captured;
            string name = reference.Trim();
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
