using System;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// Stores provider API keys in Windows Credential Manager (per-user encrypted generic credentials).
/// Keys are never written to settings.json, logs, or command-line arguments.
/// </summary>
public static class Credentials
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);

    public static string EnvName(string provider)
    {
        if (string.IsNullOrEmpty(provider)) return null;
        switch (provider.Trim().ToLowerInvariant())
        {
            case "openai": return "OPENAI_API_KEY";
            case "deepseek": return "DEEPSEEK_API_KEY";
            case "anthropic":
            case "claude": return "ANTHROPIC_API_KEY";
            case "gemini": return "GEMINI_API_KEY";
            case "openrouter": return "OPENROUTER_API_KEY";
            default: return null;
        }
    }

    public static string TargetName(string envName)
    {
        if (string.IsNullOrWhiteSpace(envName)) throw new ArgumentException("Missing credential name.");
        return "Parachuting:" + envName.Trim();
    }

    public static void Save(string envName, string secret)
    {
        string value = (secret ?? "").Trim();
        if (value.Length == 0 || value.Length > 512)
            throw new ArgumentException("Enter a valid API key.");
        foreach (char c in value)
            if (char.IsControl(c) || char.IsWhiteSpace(c))
                throw new ArgumentException("API keys cannot contain spaces or line breaks.");

        byte[] bytes = Encoding.Unicode.GetBytes(value);
        IntPtr blob = Marshal.AllocCoTaskMem(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var cred = new Credential
            {
                Type = CredTypeGeneric,
                TargetName = TargetName(envName),
                Comment = "Parachuting API key",
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CredPersistLocalMachine,
                UserName = envName.Trim()
            };
            if (!CredWrite(ref cred, 0))
                throw new InvalidOperationException("Windows Credential Manager rejected the key (" + Marshal.GetLastWin32Error() + ").");
        }
        finally
        {
            Array.Clear(bytes, 0, bytes.Length);
            byte[] zeros = new byte[bytes.Length];
            Marshal.Copy(zeros, 0, blob, zeros.Length);
            Marshal.FreeCoTaskMem(blob);
        }
    }

    public static string Read(string envName)
    {
        if (string.IsNullOrWhiteSpace(envName)) return null;
        IntPtr ptr;
        if (!CredRead(TargetName(envName), CredTypeGeneric, 0, out ptr))
            return null;
        try
        {
            var cred = (Credential)Marshal.PtrToStructure(ptr, typeof(Credential));
            if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0)
                return null;
            byte[] bytes = new byte[cred.CredentialBlobSize];
            Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
            try
            {
                return Encoding.Unicode.GetString(bytes);
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
            }
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public static bool Delete(string envName)
    {
        if (string.IsNullOrWhiteSpace(envName)) return false;
        if (CredDelete(TargetName(envName), CredTypeGeneric, 0)) return true;
        int error = Marshal.GetLastWin32Error();
        if (error == ErrorNotFound) return true;
        throw new InvalidOperationException("Could not remove the saved key (" + error + ").");
    }

    public static bool Exists(string envName)
    {
        if (string.IsNullOrWhiteSpace(envName)) return false;
        IntPtr ptr;
        if (!CredRead(TargetName(envName), CredTypeGeneric, 0, out ptr))
            return false;
        try
        {
            var cred = (Credential)Marshal.PtrToStructure(ptr, typeof(Credential));
            return cred.CredentialBlob != IntPtr.Zero && cred.CredentialBlobSize > 0;
        }
        finally
        {
            CredFree(ptr);
        }
    }

    public static string Source(string envName)
    {
        if (string.IsNullOrWhiteSpace(envName)) return "none";
        if (Exists(envName)) return "credential";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(envName))) return "env";
        return "none";
    }
}
