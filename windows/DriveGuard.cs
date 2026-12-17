using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;

public static partial class Desktop
{
    public sealed class TakeoverException : InvalidOperationException
    {
        public readonly bool Dispatched;
        internal TakeoverException(bool dispatched) : base(dispatched ?
            "You took over after input was sent. Check the target before continuing." :
            "You took over. Review a fresh capture before continuing.")
        {
            Dispatched=dispatched;
        }
    }

    static volatile DriveGuard driveGuard;
    public static bool DriveInterrupted {get {var guard=driveGuard; return guard!=null && guard.Interrupted;}}

    /// Install on the UI thread only during Drive. Dispose before asking for approval.
    public static IDisposable BeginDriveGuard(System.Windows.Window win)
    {
        win.Dispatcher.VerifyAccess();
        Require(driveGuard==null,"Drive is already active.");
        driveGuard=new DriveGuard(new WindowInteropHelper(win).Handle);
        return driveGuard;
    }

    static void CheckDrive()
    {
        var guard=driveGuard;
        Require(guard!=null,"Drive safety monitor unavailable.");
        if(guard.Interrupted) throw new TakeoverException(false);
    }

    // Only observe device activity. RID_HEADER never reads a key, scan code
    // or cursor delta. A zero device handle can be a real precision touchpad.
    sealed class DriveGuard : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Device {public ushort Page,Usage; public uint Flags; public IntPtr Window;}
        [StructLayout(LayoutKind.Sequential)]
        struct Header {public uint Type,Size; public IntPtr Device,Param;}
        [DllImport("user32")] static extern bool RegisterRawInputDevices(Device[] devices,uint count,uint size);
        [DllImport("user32")] static extern uint GetRawInputData(IntPtr handle,uint command,out Header header,ref uint size,uint headerSize);
        readonly HwndSource source;
        readonly IntPtr panel;
        public volatile bool Interrupted;

        static bool Register(IntPtr window)
        {
            uint flags=window==IntPtr.Zero ? 1u : 0x100u; // RIDEV_REMOVE or RIDEV_INPUTSINK
            var devices=new[] {
                new Device { Page=1, Usage=2, Flags=flags, Window=window },
                new Device { Page=1, Usage=6, Flags=flags, Window=window }
            };
            return RegisterRawInputDevices(devices,2,(uint)Marshal.SizeOf(typeof(Device)));
        }

        public DriveGuard(IntPtr window)
        {
            panel=window;
            source=HwndSource.FromHwnd(window);
            Require(source!=null && window!=IntPtr.Zero,"Drive safety monitor unavailable.");
            source.AddHook(Observe);
            if(!Register(window)) {
                source.RemoveHook(Observe);
                throw new InvalidOperationException("Could not monitor physical input. Drive stopped.");
            }
        }

        IntPtr Observe(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
        {
            if(message!=0x00ff || Interrupted) return IntPtr.Zero; // WM_INPUT
            Header header;
            uint length=(uint)Marshal.SizeOf(typeof(Header));
            uint expected=length;
            if(GetRawInputData(lParam,0x10000005,out header,ref length,expected)!=expected)
                Interrupted=true;
            else if(header.Type==1)
                Interrupted=GetForegroundWindow()!=panel;
            else if(header.Type==0) {
                Point cursor;
                Interrupted=!GetCursorPos(out cursor) || GetAncestor(WindowFromPoint(cursor),2)!=panel;
            }
            // Leave WM_INPUT cleanup and normal device handling to Windows.
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if(driveGuard!=this) return;
            driveGuard=null;
            Register(IntPtr.Zero);
            if(!source.IsDisposed) source.RemoveHook(Observe);
        }
    }
}
