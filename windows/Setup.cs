using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows.Forms;

// The embedded portable package is the same one offered for manual extraction.
// Never merge files into a previous installation or replace a user shortcut.
internal static class Setup
{
    private static string Folder(Environment.SpecialFolder name)
    {
        var path = Environment.GetFolderPath(name);
        if (string.IsNullOrEmpty(path)) throw new IOException("User folder unavailable: " + name);
        return path;
    }

    private static void Extract(string target)
    {
        if (Directory.Exists(target) || File.Exists(target))
            throw new IOException("Choose an unused folder. Already exists: " + target);
        var parent = Path.GetDirectoryName(target);
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, "Parachuting-" + Guid.NewGuid().ToString("N"));
        using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream("Parachuting.zip"))
        using (var archive = new ZipArchive(data, ZipArchiveMode.Read))
        {
            archive.ExtractToDirectory(staging);
        }
        foreach (var file in new[] { "Parachuting.exe", "LICENSE", @"runtime\python.exe", @"runtime\Lib\site-packages\freefall\__init__.py" })
        {
            if (!File.Exists(Path.Combine(staging, file))) throw new IOException("Missing " + file);
        }
        Directory.Move(staging, target);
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
            string target = Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "Parachuting");
            string shortcut = Path.Combine(Folder(Environment.SpecialFolder.Programs), "Parachuting.lnk");
            if (File.Exists(shortcut)) throw new IOException("Shortcut already exists: " + shortcut);
            if (MessageBox.Show("Install for this account and create a Start menu shortcut?\n\n" + target,
                "Parachuting setup", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 2;
            Extract(target);
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                dynamic link = shell.CreateShortcut(shortcut);
                link.TargetPath = Path.Combine(target, "Parachuting.exe");
                link.WorkingDirectory = target;
                link.Save();
                if (!File.Exists(shortcut)) throw new IOException("Shortcut unavailable.");
            }
            catch (Exception e)
            {
                throw new IOException("Installed at " + target + ", but Start shortcut creation failed. " + e.Message);
            }
            MessageBox.Show("Open Parachuting from Start.\n\nTo uninstall, remove its shortcut and this folder:\n" + target,
                "Parachuting installed", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception e)
        {
            if (args.Length == 0) MessageBox.Show(e.Message, "Parachuting setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}
