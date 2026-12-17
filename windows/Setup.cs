using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Setup
{
    private static string Folder(Environment.SpecialFolder name)
    {
        var path = Environment.GetFolderPath(name);
        if (string.IsNullOrEmpty(path)) throw new IOException("User folder unavailable: " + name);
        return path;
    }

    private static void Validate(string root)
    {
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Setup cannot replace a linked folder.");
        foreach (var file in new[] { "Parachuting.exe", "LICENSE", @"runtime\python.exe", @"runtime\Lib\site-packages\freefall\__init__.py" })
            if (!File.Exists(Path.Combine(root, file))) throw new IOException("Missing " + file);
    }

    private static void Extract(string target)
    {
        if (Directory.Exists(target) || File.Exists(target))
            throw new IOException("Choose an unused folder. Already exists: " + target);
        var parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, "Parachuting-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream("Parachuting.zip"))
            using (var archive = new ZipArchive(data, ZipArchiveMode.Read))
                archive.ExtractToDirectory(staging);
            Validate(staging);
            if (!File.Exists(Path.Combine(staging, "Uninstall.exe"))) throw new IOException("Missing uninstaller.");
            Directory.Move(staging, target);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }

    private static int Install()
    {
        string target = Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "Parachuting");
        string shortcut = Path.Combine(Folder(Environment.SpecialFolder.Programs), "Parachuting.lnk");
        string exe = Path.Combine(target, "Parachuting.exe");
        string backup = target + "-previous-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        bool upgrading = Directory.Exists(target);
        int result = 2;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var font = new Font("Segoe UI", 10))
        using (var titleFont = new Font("Segoe UI", 16, FontStyle.Bold))
        using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
        using (var window = new Form {
            Text = "Parachuting setup", Icon = icon, Font = font, AutoScaleMode = AutoScaleMode.Dpi,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = SystemColors.Window,
            ForeColor = SystemColors.WindowText, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterScreen
        })
        {
            var stack = new FlowLayoutPanel {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(21), Dock = DockStyle.Fill
            };
            var title = new Label { AutoSize = true, Font = titleFont,
                Text = upgrading ? "Update Parachuting" : "Install Parachuting" };
            var detail = new Label { AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false,
                Margin = new Padding(3, 8, 3, 16),
                Text = upgrading
                    ? "Close Parachuting and any apps connected to it. Setup will save your previous installation in a separate folder."
                    : "Add Parachuting to your Start menu for this Windows account. Python is included. You can choose your AI provider when the app opens." };
            var progress = new ProgressBar { Width = 420, Height = 10, Style = ProgressBarStyle.Marquee,
                Visible = false, AccessibleName = "Installation in progress" };
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var primary = new Button { Text = upgrading ? "Update" : "Install", AutoSize = true,
                Padding = new Padding(14, 5, 14, 5), BackColor = SystemColors.Highlight,
                ForeColor = SystemColors.HighlightText, FlatStyle = FlatStyle.Flat };
            var cancel = new Button { Text = "Cancel", AutoSize = true, Padding = new Padding(14, 5, 14, 5),
                UseVisualStyleBackColor = true, DialogResult = DialogResult.Cancel };
            actions.Controls.AddRange(new Control[] { primary, cancel });
            stack.Controls.AddRange(new Control[] { title, detail, progress, actions });
            window.Controls.Add(stack);
            window.CancelButton = cancel;
            window.AcceptButton = primary;
            bool busy = false;
            window.FormClosing += (sender, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            primary.Click += async delegate {
                if (busy) return;
                if (result == 0)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = target, UseShellExecute = false });
                        window.Close();
                    }
                    catch (Exception)
                    {
                        detail.Text = "Parachuting is installed. Open Start, search for Parachuting and select it to launch.";
                    }
                    return;
                }
                busy = true;
                primary.Enabled = cancel.Enabled = false;
                progress.Visible = true;
                title.Text = upgrading ? "Updating Parachuting…" : "Installing Parachuting…";
                detail.Text = "Setting up the app and its Start menu shortcut. Keep this window open.";
                try
                {
                    await InstallFiles(target, shortcut, exe, backup, upgrading);
                    result = 0;
                    title.Text = "Parachuting is ready";
                    detail.Text = "Open Parachuting now or find it later in Start." +
                        (upgrading ? "\n\nYour previous installation is saved in\n" + backup : "");
                    primary.Text = "Open Parachuting";
                    cancel.Text = "Finish";
                }
                catch (Exception error)
                {
                    result = 1;
                    title.Text = "Setup could not finish";
                    detail.Text = (error is UnauthorizedAccessException
                        ? "Check that you can save files in your Windows account."
                        : "Close Parachuting and any connected apps, then check that you have enough disk space.") +
                        "\n\n" + error.Message;
                    primary.Text = "Try again";
                    cancel.Text = "Close";
                }
                finally
                {
                    busy = false;
                    progress.Visible = false;
                    primary.Enabled = cancel.Enabled = true;
                }
            };
            window.ShowDialog();
        }
        return result;
    }

    private static async Task InstallFiles(string target, string shortcut, string exe, string backup, bool upgrading)
    {
        bool existingLink = File.Exists(shortcut);
        if (upgrading) Validate(target);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic link = shell.CreateShortcut(shortcut);
        if (existingLink && !string.Equals(link.TargetPath, exe, StringComparison.OrdinalIgnoreCase))
            throw new IOException("This Start menu shortcut already belongs to another program.");
        // Older previews have no file inventory. Preserve that entire folder instead of merging trees.
        string incoming = target + "-incoming-" + Guid.NewGuid().ToString("N");
        await Task.Run(() => Extract(incoming));
        bool moved = false, published = false, createdLink = false;
        try
        {
            if (upgrading) { Directory.Move(target, backup); moved = true; }
            Directory.Move(incoming, target);
            published = true;
            if (!existingLink)
            {
                link.TargetPath = exe;
                link.WorkingDirectory = target;
                link.Save();
                createdLink = File.Exists(shortcut);
                if (!createdLink) throw new IOException("Shortcut unavailable.");
            }
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Parachuting"))
            {
                key.SetValue("DisplayName", "Parachuting");
                // AssemblyVersion stays fixed across previews. Installed Apps needs the release label.
                var version = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    typeof(Setup).Assembly, typeof(AssemblyInformationalVersionAttribute));
                key.SetValue("DisplayVersion", version.InformationalVersion);
                key.SetValue("InstallLocation", target);
                key.SetValue("DisplayIcon", exe);
                key.SetValue("NoModify", 1);
                key.SetValue("NoRepair", 1);
                key.SetValue("UninstallString", "\"" + Path.Combine(target, "Uninstall.exe") + "\"");
            }
        }
        catch
        {
            if (createdLink) File.Delete(shortcut);
            if (published) Directory.Move(target, incoming);
            if (moved) Directory.Move(backup, target);
            if (Directory.Exists(incoming)) Directory.Delete(incoming, true);
            throw;
        }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "/extract")
            {
                Extract(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.Length != 0) throw new ArgumentException("Usage: ParachutingSetup.exe [/extract NEW_FOLDER]");
            return Install();
        }
        catch (Exception e)
        {
            if (args.Length == 0) MessageBox.Show(e.Message, "Parachuting setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
