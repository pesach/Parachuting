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

    private static void Install()
    {
        string target = Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "Parachuting");
        string shortcut = Path.Combine(Folder(Environment.SpecialFolder.Programs), "Parachuting.lnk");
        string exe = Path.Combine(target, "Parachuting.exe");
        string backup = target + "-previous-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        bool upgrading = Directory.Exists(target);
        bool existingLink = File.Exists(shortcut);
        if (upgrading) Validate(target);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic link = shell.CreateShortcut(shortcut);
        if (existingLink && !string.Equals(link.TargetPath, exe, StringComparison.OrdinalIgnoreCase))
            throw new IOException("This Start menu shortcut already belongs to another program.");
        string prompt = upgrading
            ? "Close Parachuting, then choose OK to upgrade. The previous folder will be saved here.\n\n" + backup
            : "Install for this account and create a Start menu shortcut?\n\n" + target;
        if (MessageBox.Show(prompt, "Parachuting setup", MessageBoxButtons.OKCancel,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            throw new OperationCanceledException();

        // Older previews have no file inventory. Preserve that entire folder instead of merging trees.
        string incoming = target + "-incoming-" + Guid.NewGuid().ToString("N");
        Extract(incoming);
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
                key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString());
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
        MessageBox.Show("Open Parachuting from Start. To uninstall, use Settings > Apps > Installed apps." +
            (upgrading ? "\n\nPrevious version saved at\n" + backup : ""),
            "Parachuting installed", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            Install();
            return 0;
        }
        catch (OperationCanceledException) { return 2; }
        catch (Exception e)
        {
            if (args.Length == 0) MessageBox.Show(e.Message, "Parachuting setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
