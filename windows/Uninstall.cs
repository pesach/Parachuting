using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Uninstall
{
    private const string Registration = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Parachuting";
    private const int MoveFileDelayUntilReboot = 4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

    private static string Digest(string file)
    {
        using (var sha = SHA256.Create())
        using (var bytes = File.OpenRead(file))
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    private static void RejectLink(string file)
    {
        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Cannot uninstall through a linked path. Check " + file);
    }

    // Use the inventory compiled into this particular build. Never follow a user-editable manifest.
    private static List<string> OwnedFiles(string root, bool verify)
    {
        RejectLink(root);
        var files = new List<string>();
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("installed.sha256")))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string path = Path.GetFullPath(Path.Combine(root, line.Substring(65)));
                if (!path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid inventory.");
                if (File.Exists(path))
                {
                    for (string part = path; part != root; part = Path.GetDirectoryName(part)) RejectLink(part);
                    if (Digest(path) == line.Substring(0, 64)) { files.Add(path); continue; }
                }
                if (verify) throw new IOException("Package verification failed at " + path);
            }
        }
        if (files.Count == 0 && verify) throw new IOException("No package inventory.");
        return files;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var self = Assembly.GetExecutingAssembly().Location;
            if (args.Length == 1 && args[0] == "/verify")
            {
                OwnedFiles(Path.GetDirectoryName(self), true);
                return 0;
            }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (home.Length == 0 || menu.Length == 0) throw new IOException("User folders unavailable.");
            string root = Path.Combine(home, "Programs", "Parachuting");
            string remover = Path.Combine(root, "Uninstall.exe");
            using (var key = Registry.CurrentUser.OpenSubKey(Registration))
                if (key == null || !string.Equals(key.GetValue("InstallLocation") as string, root, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("No installed copy found. For a portable copy, remove the extracted folder.");
            RejectLink(root);
            RejectLink(remover);
            if (args.Length == 0)
            {
                if (!string.Equals(self, remover, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Uninstall the installed copy from Windows Settings.");
                // Run outside the installation so Windows can release the original executable.
                string temp = Path.Combine(Path.GetTempPath(), "Parachuting-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(self, temp);
                Process.Start(new ProcessStartInfo(temp, "/remove") { UseShellExecute = false });
                return 0;
            }
            if (args.Length != 1 || args[0] != "/remove" || Digest(self) != Digest(remover)) return 1;
            MoveFileEx(self, null, MoveFileDelayUntilReboot);
            if (MessageBox.Show("Close Parachuting, then choose OK to remove this installation.\n\n" + root +
                "\n\nChanged files, settings, saved API keys and previous versions will stay unless you remove them next.",
                "Uninstall Parachuting", MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return 2;

            var files = OwnedFiles(root, false);
            // Fail before removing files if the desktop app or bundled runtime is still running.
            foreach (var file in files)
                if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) { }
            var dirs = new HashSet<string>();
            foreach (var file in files)
            {
                File.Delete(file);
                for (var dir = Path.GetDirectoryName(file); dir != root; dir = Path.GetDirectoryName(dir)) dirs.Add(dir);
            }
            var ordered = new List<string>(dirs);
            ordered.Sort((a,b) => b.Length.CompareTo(a.Length));
            foreach (var dir in ordered)
                if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);

            string shortcut = Path.Combine(menu, "Parachuting.lnk");
            if (File.Exists(shortcut))
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
                dynamic link = shell.CreateShortcut(shortcut);
                if (string.Equals(link.TargetPath, Path.Combine(root, "Parachuting.exe"), StringComparison.OrdinalIgnoreCase))
                    File.Delete(shortcut);
            }
            File.Delete(remover);
            Registry.CurrentUser.DeleteSubKey(Registration, false);
            if (Directory.GetFileSystemEntries(root).Length == 0) Directory.Delete(root);
            string[] keyNames = { "OPENAI_API_KEY", "ANTHROPIC_API_KEY", "GEMINI_API_KEY", "OPENROUTER_API_KEY", "DEEPSEEK_API_KEY" };
            bool hasKeys = false;
            foreach (var name in keyNames) if (Credentials.Exists(name)) { hasKeys = true; break; }
            if (hasKeys && MessageBox.Show("Also remove API keys saved by Parachuting in Windows Credential Manager?",
                "Uninstall Parachuting", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                foreach (var name in keyNames) Credentials.Delete(name);
            }
            return 0;
        }
        catch (Exception ex)
        {
            if (args.Length == 1 && args[0] == "/verify") Console.Error.WriteLine(ex.Message);
            else MessageBox.Show(ex.Message, "Uninstall Parachuting", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
