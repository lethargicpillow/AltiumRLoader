// Copyright (C) 2026 lethargicpillow and AltiumRLoader contributors.
// GPL-3.0-only; additional permission under GPLv3 section 7: see LICENSE-NOTICE.md.
using System;
using System.IO;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;
using AltiumRLoader.Shared;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length < 1 || args.Length > 2 || !Uri.TryCreate(args[0], UriKind.Absolute, out var part)
            || !BrowserForm.IsSite(part) || !part.AbsolutePath.StartsWith("/parts/", StringComparison.Ordinal)
            || !part.AbsolutePath.EndsWith("/view-part/", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Usage: BrowserProbe https://www.snapeda.com/parts/MPN/Manufacturer/view-part/");
            return 2;
        }
        // Strip tracking parameters; never persist signed URLs.
        part = new UriBuilder(part) { Query = "", Fragment = "" }.Uri;
        string runId = Guid.NewGuid().ToString("N");
        if (args.Length == 2)
        {
            if (!Guid.TryParseExact(args[1],"N",out var supplied)) return 2;
            runId = supplied.ToString("N");
        }
        ApplicationConfiguration.Initialize();
        using var form = new BrowserForm(part,runId);
        Application.Run(form);
        return form.Succeeded ? 0 : 1;
    }
}

internal sealed class BrowserForm : Form
{
    private const long Limit = 64L * 1024 * 1024;
    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    private readonly Label status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8,0,8,0) };
    private readonly Button partButton = new() { Text = "Selected component", AutoSize = true, Enabled = false };
    private readonly Button loginButton = new() { Text = "Sign in", AutoSize = true, Enabled = false };
    private readonly Button clearButton = new() { Text = "Forget sign-in", AutoSize = true, Enabled = false };
    private readonly CheckBox remember = new() { Text = "Remember password", AutoSize = true, Enabled = false };
    private readonly Button reloadButton = new() { Text = "Reload", AutoSize = true, Enabled = false };
    private bool clearing;
    private bool closing;
    private string RememberFile => Path.Combine(root,"remember-password.txt");
    private readonly Uri part;
    private readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AltiumRLoader", "browser-probe");
    private readonly string runId;
    private string? captureDir;
    private CoreWebView2DownloadOperation? active;
    public bool Succeeded { get; private set; }

    internal BrowserForm(Uri part, string runId)
    {
        this.part = part;
        this.runId = runId;
        Text = "AltiumRLoader - SnapMagic";
        AutoScaleMode = AutoScaleMode.Font;
        Font = SystemFonts.MessageBoxFont;
        Width = 1200; Height = 850;
        MinimumSize = new Size(480,360);
        BackColor = Color.FromArgb(52,52,52);
        ForeColor = Color.Gainsboro;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        Controls.Add(layout);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(6), Margin = Padding.Empty };
        foreach (var button in new[]{loginButton,partButton,reloadButton,clearButton})
        {
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.BackColor = Color.FromArgb(68,68,68);
            button.ForeColor = Color.Gainsboro;
            button.FlatAppearance.BorderColor = Color.FromArgb(95,95,95);
            button.MinimumSize = new Size(0,30);
            button.Padding = new Padding(6,0,6,0);
            button.Margin = new Padding(3);
        }
        remember.Margin = new Padding(9,8,3,3);
        bar.Controls.AddRange(new Control[] { loginButton, partButton, reloadButton, clearButton, remember });
        layout.Controls.Add(bar,0,0);
        web.Margin = Padding.Empty;
        layout.Controls.Add(web,0,1);
        layout.Controls.Add(status,0,2);
        status.Text = "Initializing browser...";
        reloadButton.Click += (_,_) => web.CoreWebView2.Reload();
        loginButton.Click += (_, _) => web.CoreWebView2.Navigate("https://www.snapeda.com/account/login/");
        partButton.Click += (_, _) => web.CoreWebView2.Navigate(part.AbsoluteUri);
        clearButton.Click += async (_, _) => await ForgetSignIn();
        remember.CheckedChanged += (_,_) =>
        {
            if (web.CoreWebView2 == null || !remember.Enabled) return;
            try {
                web.CoreWebView2.Settings.IsPasswordAutosaveEnabled = remember.Checked;
                Directory.CreateDirectory(root);
                File.WriteAllText(RememberFile,remember.Checked ? "1" : "0");
            } catch (Exception ex) { status.Text = "Password setting failed: " + ex.GetType().Name; }
        };
        Shown += async (_, _) => await Initialize();
        FormClosing += (_, _) =>
        {
            closing = true;
            if (active?.State == CoreWebView2DownloadState.InProgress)
                active.Cancel();
        };
    }

    private static bool Https(Uri u) => u.Scheme == "https" && u.IsDefaultPort && u.UserInfo.Length == 0;
    internal static bool IsSite(Uri u) => Https(u) && (u.Host == "www.snapeda.com" || u.Host == "snapeda.com");
    private static bool IsStorage(Uri u) => Https(u) && u.Host == "snapeda.s3.amazonaws.com";

    private async Task Initialize()
    {
        try
        {
            Directory.CreateDirectory(root);
            // One dedicated persistent profile per Windows user. Capture IDs remain unique.
            // Remove inherited arbitrary WebView2 flags and profile/runtime
            // overrides from this process only. Admin policies still apply.
            foreach(var name in new[]{"WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS","WEBVIEW2_BROWSER_EXECUTABLE_FOLDER","WEBVIEW2_USER_DATA_FOLDER","WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER","WEBVIEW2_WAIT_FOR_SCRIPT_DEBUGGER","WEBVIEW2_RELEASE_CHANNELS","WEBVIEW2_CHANNEL_SEARCH_KIND"}){
                Environment.SetEnvironmentVariable(name,null,EnvironmentVariableTarget.Process);
            }
            var network=NetworkSettings.Load();
            var envOptions=new CoreWebView2EnvironmentOptions();
            envOptions.AdditionalBrowserArguments=network.BrowserArguments();
            envOptions.ExclusiveUserDataFolderAccess=true;
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(root, "profiles", "snapmagic"),options:envOptions);
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = false;
            await web.EnsureCoreWebView2Async(env, options);
            if (IsDisposed) return;
            var core = web.CoreWebView2;
            // Dedicated profile; browser-owned password manager prompts before saving.
            // No password or cookie extraction, no automatic form submission.
            remember.Checked = !File.Exists(RememberFile) || File.ReadAllText(RememberFile).Trim() == "1";
            core.Settings.IsPasswordAutosaveEnabled = remember.Checked;
            remember.Enabled = true;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.NavigationStarting += (_, e) =>
            {
                if (clearing && e.Uri == "about:blank") return;
                if (clearing || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || !(IsSite(u) || IsStorage(u)))
                {
                    e.Cancel = true;
                    status.Text = "Navigation outside the approved provider hosts blocked.";
                }
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && IsSite(u))
                    core.Navigate(u.AbsoluteUri);
            };
            core.NavigationCompleted += (_,e) =>
            {
                if (clearing || closing || Succeeded || active != null) return;
                status.Text = e.IsSuccess
                    ? "Sign in if requested; choose Altium on the selected part."
                    : "Page load failed: " + e.WebErrorStatus + ". Use Reload or Selected component.";
            };
            core.DownloadStarting += DownloadStarting;
            partButton.Enabled = loginButton.Enabled = reloadButton.Enabled = clearButton.Enabled = true;
            status.Text = "Loading selected component...";
            core.Navigate(part.AbsoluteUri);
        }
        catch (Exception ex)
        {
            status.Text = "WebView2 initialization failed: " + ex.GetType().Name;
            Console.Error.WriteLine(status.Text);
        }
    }

    private async Task ForgetSignIn()
    {
        if (clearing || active != null || web.CoreWebView2 == null) return;
        if (MessageBox.Show(this, "Clear the dedicated SnapMagic browser profile, including saved session and site preferences? Downloaded models are kept.",
                "Forget sign-in", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        clearing = true;
        clearButton.Enabled = loginButton.Enabled = partButton.Enabled = reloadButton.Enabled = remember.Enabled = false;
        try
        {
            // Navigate away before clearing to avoid page scripts recreating storage.
            var core = web.CoreWebView2;
            core.Stop();
            var navigated = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler<CoreWebView2NavigationCompletedEventArgs> completed = (_, e) =>
            {
                if (core.Source == "about:blank" && e.IsSuccess) navigated.TrySetResult(true);
            };
            core.NavigationCompleted += completed;
            try
            {
                core.Navigate("about:blank");
                await navigated.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally { core.NavigationCompleted -= completed; }
            await core.Profile.ClearBrowsingDataAsync();
            core.Settings.IsPasswordAutosaveEnabled = false;
            remember.Checked = false;
            File.WriteAllText(RememberFile,"0");
            if (!IsDisposed) { status.Text = "Local browser profile cleared. Sign in again when needed."; }
        }
        catch (Exception ex)
        {
            if (!IsDisposed) status.Text = "Could not clear browser profile: " + ex.GetType().Name;
        }
        finally
        {
            clearing = false;
            if (!IsDisposed) clearButton.Enabled = loginButton.Enabled = partButton.Enabled = reloadButton.Enabled = remember.Enabled = true;
        }
    }

    private void DownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var op = e.DownloadOperation;
        // The probe accepts one download only, from the observed provider bucket.
        if (clearing || active != null || Succeeded || !Uri.TryCreate(op.Uri, UriKind.Absolute, out var uri)
            || !IsStorage(uri) || op.TotalBytesToReceive > Limit)
        {
            e.Cancel = true;
            status.Text = "Download blocked (unexpected origin, size or concurrent download).";
            return;
        }
        var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        var sourceFilename = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
        if (ext is not (".zip" or ".intlib" or ".schlib" or ".pcblib" or ".lia"))
        {
            e.Cancel = true;
            status.Text = "Download blocked (unsupported file extension).";
            return;
        }
        try
        {
            captureDir = Path.Combine(root, "captures", runId);
            Directory.CreateDirectory(captureDir);
            string staging = Path.Combine(captureDir, "pending" + ext);
            string final = Path.Combine(captureDir, "model" + ext);
            if (File.Exists(staging) || File.Exists(final)) throw new IOException();
            e.ResultFilePath = staging;
            e.Handled = true;
            active = op;
            status.Text = "Receiving selected model...";
            op.BytesReceivedChanged += (_, _) =>
            {
                if (op.BytesReceived > Limit && op.State == CoreWebView2DownloadState.InProgress)
                    op.Cancel();
            };
            op.StateChanged += (_, _) =>
            {
                if (op.State == CoreWebView2DownloadState.InProgress) return;
                if (op.State == CoreWebView2DownloadState.Interrupted)
                {
                    status.Text = "Download interrupted: " + op.InterruptReason;
                    Console.Error.WriteLine(status.Text);
                    TryDelete(staging);
                    active = null;
                    return;
                }
                try
                {
                    var bytes = new FileInfo(staging).Length;
                    if (bytes <= 0 || bytes > Limit || !SignatureMatches(staging, ext))
                        throw new InvalidDataException();
                    File.Move(staging, final, overwrite: false);
                    Console.WriteLine(JsonSerializer.Serialize(new { path = final, bytes, extension = ext, source_filename = sourceFilename, validation = "signature_only" }));
                    Succeeded = true;
                    Console.Out.Flush();
                    status.Text = "Download complete. Returning to Altium...";
                    // Close on the UI message queue, after the download callback returns.
                    // The host waits for process exit before parsing the one JSON record.
                    if (!closing && !IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(() => { if (!closing && !IsDisposed) Close(); }));
                }
                catch (Exception ex)
                {
                    TryDelete(staging);
                    status.Text = "Artifact rejected: " + ex.GetType().Name;
                    Console.Error.WriteLine(status.Text);
                }
                finally { active = null; }
            };
        }
        catch (Exception ex)
        {
            e.Cancel = true;
            status.Text = "Cannot prepare capture: " + ex.GetType().Name;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    private static bool SignatureMatches(string path, string ext)
    {
        Span<byte> header = stackalloc byte[16];
        using var stream = File.OpenRead(path);
        int n = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        var h = header[..n];
        if (ext == ".zip") return h.StartsWith(new byte[] { 0x50, 0x4b, 3, 4 });
        if (ext == ".lia") return h.StartsWith("ACCEL_ASCII"u8);
        return h.StartsWith(new byte[] { 0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1 });
    }
}
