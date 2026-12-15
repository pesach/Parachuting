using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

public static class Desktop
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Mouse { public int X, Y, Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Key { public ushort Vk, Scan; public int Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)]
    struct Payload { [FieldOffset(0)] public Mouse Mouse; [FieldOffset(0)] public Key Key; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public int Type; public Payload Data; }
    delegate bool EnumProc(IntPtr h, IntPtr p);

    [DllImport("user32")] static extern bool EnumWindows(EnumProc callback, IntPtr p);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder title, int size);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, int flags);
    [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, int flag);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32")] static extern int GetSystemMetrics(int id);
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] static extern uint SendInput(uint n, Input[] events, int size);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);

    sealed class Pixels : IDisposable
    {
        readonly IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        public Pixels() { Require(previous != IntPtr.Zero, "Per-monitor DPI awareness unavailable."); }
        public void Dispose() { SetThreadDpiAwarenessContext(previous); }
    }

    class Target
    {
        public int Pid, Thread;
        public long Started;
        public Rect Frame;
        public bool Captured;
        public long Stamp;
    }
    static readonly object Sync = new object();
    static readonly Dictionary<long, Target> Targets = new Dictionary<long, Target>();
    static readonly int Self = Process.GetCurrentProcess().Id;

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static Target Identify(IntPtr h)
    {
        int pid, cloak;
        int thread = GetWindowThreadProcessId(h, out pid);
        if (thread == 0 || pid == Self || !IsWindowVisible(h) || !IsWindowEnabled(h) ||
            IsIconic(h) || GetAncestor(h, 2) != h ||
            DwmGetWindowAttribute(h, 14, out cloak, 4) != 0 || cloak != 0) return null;
        using (var process = Process.GetProcessById(pid))
            return new Target { Pid=pid, Thread=thread, Started=process.StartTime.ToFileTimeUtc() };
    }

    static bool Same(Target a, Target b)
    {
        return a != null && b != null && a.Pid == b.Pid && a.Thread == b.Thread && a.Started == b.Started;
    }

    /// Enumerates eligible top-level windows. Refresh retains frame state only for the same owner.
    public static Dictionary<long,string> Windows()
    {
        var list = new Dictionary<long,string>();
        var found = new Dictionary<long,Target>();
        bool ok = EnumWindows(delegate(IntPtr h, IntPtr ignored) {
            try
            {
                Target t = Identify(h);
                if (t == null) return true;
                var title = new StringBuilder(512);
                if (GetWindowText(h, title, title.Capacity) > 0)
                {
                    list[h.ToInt64()] = title.ToString();
                    found[h.ToInt64()] = t;
                }
            }
            catch (System.ComponentModel.Win32Exception) { } // Protected process.
            catch (ArgumentException) { } // Exited during enumeration.
            catch (InvalidOperationException) { }
            return true;
        }, IntPtr.Zero);
        Require(ok, "Could not enumerate windows.");
        lock (Sync)
        {
            foreach (var old in new List<long>(Targets.Keys))
                if (!found.ContainsKey(old)) Targets.Remove(old);
            foreach (var item in found)
            {
                Target prior;
                if (!Targets.TryGetValue(item.Key, out prior) || !Same(prior, item.Value))
                    Targets[item.Key] = item.Value;
            }
        }
        return list;
    }

    static Target Lookup(IntPtr h)
    {
        Target t;
        Target current = Identify(h);
        lock (Sync)
            Require(Targets.TryGetValue(h.ToInt64(), out t) && Same(t, current),
                "The target changed, closed or is unavailable. Select it again.");
        return t;
    }

    static Rect Bounds(IntPtr h)
    {
        Rect r;
        Require(GetWindowRect(h, out r) && r.Right > r.Left && r.Bottom > r.Top &&
            r.Right - r.Left <= 16384 && r.Bottom - r.Top <= 16384 &&
            (long)(r.Right - r.Left) * (r.Bottom - r.Top) <= 40000000,
            "Window dimensions are unavailable or too large.");
        return r;
    }

    static void Check(IntPtr h, Target t, Rect frame)
    {
        Require(Lookup(h) == t && Bounds(h).Equals(frame), "Target moved or changed. Capture again.");
    }

    /// Returns only the selected window as base64 JPEG, never the desktop behind it.
    public static string Capture(long hwnd)
    {
        using (new Pixels())
        {
            var h = new IntPtr(hwnd);
            Target t = Lookup(h);
            lock (Sync) t.Captured = false;
            Rect r = Bounds(h);
            using (var bmp = new Bitmap(r.Right-r.Left, r.Bottom-r.Top, PixelFormat.Format24bppRgb))
            using (var stream = new MemoryStream())
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    var dc = g.GetHdc();
                    try { Require(PrintWindow(h, dc, 2), "Window capture was refused."); }
                    finally { g.ReleaseHdc(dc); }
                }
                bool visible = false;
                int first = bmp.GetPixel(0,0).ToArgb();
                for (int y=0; y<bmp.Height && !visible; y+=Math.Max(1,bmp.Height/64))
                    for (int x=0; x<bmp.Width; x+=Math.Max(1,bmp.Width/64))
                        if (bmp.GetPixel(x,y).ToArgb() != first) { visible = true; break; }
                Require(visible, "Window capture is blank. Try a different window.");
                bmp.Save(stream, ImageFormat.Jpeg);
                Check(h, t, r);
                lock (Sync)
                {
                    t.Frame = r;
                    t.Stamp = Stopwatch.GetTimestamp();
                    t.Captured = true;
                }
                return Convert.ToBase64String(stream.ToArray());
            }
        }
    }

    static Rect Current(IntPtr h, Target t, bool consume)
    {
        Rect r;
        lock (Sync)
        {
            Require(t.Captured && Stopwatch.GetTimestamp()-t.Stamp < 120L*Stopwatch.Frequency,
                "Capture the selected window again before acting.");
            if (consume) t.Captured = false;
            r = t.Frame;
        }
        Check(h,t,r);
        return r;
    }

    /// Rejects expired, consumed, moved or unavailable windows.
    public static void Validate(long hwnd)
    {
        using (new Pixels())
        {
            var h = new IntPtr(hwnd);
            Current(h, Lookup(h), false);
        }
    }

    // Walk only the chosen subtree. FromPoint would instead return an overlapping application.
    static AutomationElement Walk(AutomationElement parent, System.Windows.Point? point,
        StringBuilder names, Rect r, int depth, ref int budget, bool editOnly = false)
    {
        if (editOnly) Require(depth < 32 && budget > 0, "Cannot resolve a unique edit field.");
        if (depth >= 32 || budget <= 0) return null;
        AutomationElement edit = null;
        bool hit = false;
        var walker = TreeWalker.ControlViewWalker;
        for (var e=walker.GetFirstChild(parent); e != null && budget > 0; e=walker.GetNextSibling(e))
        {
            --budget;
            var info = e.Current;
            if (info.IsOffscreen) continue;
            var box = info.BoundingRectangle;
            if (point.HasValue && !box.Contains(point.Value)) continue;
            if (info.IsPassword)
            {
                Require(!point.HasValue,"Password controls are excluded.");
                continue;
            }
            if (names != null && info.ControlType == ControlType.Edit)
            {
                // Some providers expose the text as Name or on children of the edit.
                if (!box.IsEmpty && info.IsEnabled)
                    names.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                        "edit ({0:0},{1:0}) text field\n", box.X+box.Width/2-r.Left, box.Y+box.Height/2-r.Top);
                continue;
            }
            if (names != null && !box.IsEmpty &&
                info.ControlType != ControlType.Document && info.ControlType != ControlType.Text)
            {
                string name = info.Name;
                if (!String.IsNullOrWhiteSpace(name))
                {
                    name = name.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
                    names.AppendFormat("{0} ({1:0},{2:0}) {3}\n", info.LocalizedControlType,
                        box.X+box.Width/2-r.Left, box.Y+box.Height/2-r.Top, name.Substring(0, Math.Min(120,name.Length)));
                }
            }
            if (editOnly)
            {
                // A second overlapping branch makes the intended field ambiguous.
                Require(!hit && info.IsEnabled, "Overlapping or disabled controls at this point.");
                hit = true;
            }
            var child = Walk(e, point, names, r, depth+1, ref budget, editOnly);
            if (editOnly)
            {
                if (info.ControlType == ControlType.Edit)
                {
                    Require(child == null, "More than one edit field at this point.");
                    edit = e;
                }
                else edit = child;
            }
            else if (point.HasValue) return child ?? e;
        }
        return edit;
    }

    /// Reports bounded accessibility labels and center coordinates, never UIA field values.
    public static string Inspect(long hwnd)
    {
        using (new Pixels())
        {
            var h = new IntPtr(hwnd);
            var t = Lookup(h);
            Rect r = Current(h,t,false);
            var names = new StringBuilder();
            int budget = 160;
            Walk(AutomationElement.FromHandle(h), null, names, r, 0, ref budget);
            Check(h,t,r);
            return names.ToString();
        }
    }

    // Resolve only explicit, single-button requests. Never infer a click from
    // instructions in the window, or choose between two controls with the same label.
    public static int[] NamedButton(long hwnd, string name)
    {
        using (new Pixels())
        {
            var h=new IntPtr(hwnd);
            var target=Lookup(h);
            var r=Current(h,target,false);
            var root=AutomationElement.FromHandle(h);
            var buttons=root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
            int[] found=null;
            foreach(AutomationElement button in buttons)
            {
                var info=button.Current;
                if(info.IsOffscreen || info.IsPassword ||
                   !String.Equals(info.Name.Trim(),name,StringComparison.OrdinalIgnoreCase)) continue;
                Require(found==null,"Multiple buttons have that name. Specify the surrounding controls.");
                Require(info.IsEnabled,"The requested button is disabled.");
                var box=info.BoundingRectangle;
                Require(!box.IsEmpty && box.Width>0 && box.Height>0,"Button has no visible bounds.");
                int x=(int)Math.Floor(box.X+box.Width/2), y=(int)Math.Floor(box.Y+box.Height/2);
                Require(x>=r.Left && y>=r.Top && x<r.Right && y<r.Bottom,"Button outside target window.");
                found=new[]{x-r.Left,y-r.Top};
            }
            Check(h,target,r);
            return found;
        }
    }

    static AutomationElement Focus(AutomationElement root)
    {
        var focused = AutomationElement.FocusedElement;
        for (var e=focused; e != null; e=TreeWalker.RawViewWalker.GetParent(e))
        {
            Require(!e.Current.IsPassword, "Password fields are excluded.");
            if (Automation.Compare(e,root)) return focused;
        }
        throw new InvalidOperationException("Focus a control in the selected window first.");
    }

    static string Background(IntPtr h, Target t, Rect r, string op, Point p, string text, int amount, System.Threading.CancellationToken token)
    {
        var root = AutomationElement.FromHandle(h);
        var walker = TreeWalker.ControlViewWalker;
        int budget = 500;
        var point = new System.Windows.Point(p.X,p.Y);
        var e = Walk(root, point, null, r, 0, ref budget, op == "type");
        Require(e != null && budget > 0, "Could not locate a safe control at this point.");
        for (; e != null; e=walker.GetParent(e))
        {
            bool atRoot = Automation.Compare(e, root);
            if (atRoot && op != "scroll") break;
            Require(e.Current.IsEnabled && !e.Current.IsPassword, "Control disabled or protected.");
            object action;
            if (op == "click")
            {
                var kind = e.Current.ControlType;
                // A selectable item may also offer Invoke, which can open it instead of selecting it.
                var pattern = InvokePattern.Pattern;
                if (kind == ControlType.CheckBox || (kind == ControlType.Button &&
                    e.TryGetCurrentPattern(TogglePattern.Pattern, out action)))
                    pattern = TogglePattern.Pattern;
                else if (kind == ControlType.RadioButton || kind == ControlType.TabItem ||
                    kind == ControlType.ListItem || kind == ControlType.TreeItem || kind == ControlType.DataItem)
                    pattern = SelectionItemPattern.Pattern;

                if (e.TryGetCurrentPattern(pattern, out action))
                {
                    var ancestor = e;
                    int remaining = 32;
                    while (ancestor != null && remaining-- > 0 && !Automation.Compare(ancestor,root))
                        ancestor = walker.GetParent(ancestor);
                    Require(ancestor != null && Automation.Compare(ancestor,root), "Control left the selected window.");
                    var current = e.Current;
                    Require(current.ControlType == kind && current.IsEnabled && !current.IsPassword &&
                        !current.IsOffscreen && current.BoundingRectangle.Contains(point), "Control changed before click.");
                    Check(h,t,r);
                    token.ThrowIfCancellationRequested();
                    if (pattern == TogglePattern.Pattern)
                    {
                        ((TogglePattern)action).Toggle();
                        return "Requested toggle.";
                    }
                    if (pattern == SelectionItemPattern.Pattern)
                    {
                        ((SelectionItemPattern)action).Select();
                        return "Requested selection.";
                    }
                    ((InvokePattern)action).Invoke();
                    return "Invoked control.";
                }
                Require(pattern == InvokePattern.Pattern, "This control does not support background selection or toggling.");
            }
            if (op == "scroll" && e.TryGetCurrentPattern(ScrollPattern.Pattern, out action))
            {
                var scroll = (ScrollPattern)action;
                Require(scroll.Current.VerticallyScrollable, "Control cannot scroll vertically.");
                for (int i=0;i<Math.Abs(amount);++i)
                {
                    Check(h,t,r);
                    token.ThrowIfCancellationRequested();
                    scroll.Scroll(ScrollAmount.NoAmount, amount>0 ? ScrollAmount.SmallDecrement : ScrollAmount.SmallIncrement);
                }
                return "Requested vertical scroll.";
            }
            if (op == "type")
            {
                Require(e.TryGetCurrentPattern(ValuePattern.Pattern, out action), "No writable field at this point.");
                var value = (ValuePattern)action;
                var current = e.Current;
                Require(current.ControlType == ControlType.Edit && current.IsEnabled && !current.IsOffscreen &&
                    !current.IsPassword && current.BoundingRectangle.Contains(point) && !value.Current.IsReadOnly,
                    "The selected edit field changed or is not writable.");
                Check(h,t,r);
                token.ThrowIfCancellationRequested();
                value.SetValue(text);
                return "Set field contents.";
            }
            if (atRoot) break;
        }
        throw new InvalidOperationException("No compatible background action. Drive mode requires explicit approval.");
    }

    static readonly Dictionary<string,ushort> Keys = new Dictionary<string,ushort>(StringComparer.OrdinalIgnoreCase) {
        {"tab",9},{"enter",13},{"return",13},{"escape",27},{"esc",27},{"space",32},
        {"pageup",33},{"pagedown",34},{"end",35},{"home",36},{"left",37},{"up",38},{"right",39},{"down",40},
        {"backspace",8},{"delete",46}
    };

    static Input Keyboard(ushort vk, ushort scan, int flags)
    {
        return new Input { Type=1, Data=new Payload { Key=new Key { Vk=vk, Scan=scan, Flags=flags } } };
    }

    // Keep shortcuts limited to selection and navigation. Send modifier-up in the
    // same batch so cancellation cannot split an approved chord.
    static Input[] KeyStroke(string text)
    {
        string[] parts = (text ?? "").ToLowerInvariant().Split('+');
        ushort key, modifier = 0;
        if (parts.Length == 2)
        {
            if (parts[0] == "ctrl" || parts[0] == "control") modifier = 17;
            else if (parts[0] == "shift") modifier = 16;
            Require(modifier != 0, "Unsupported modifier.");
        }
        Require(parts.Length <= 2, "Only one modifier is supported.");
        string name = parts[parts.Length - 1];
        if (modifier == 17 && name == "a") key = 65;
        else
        {
            Require(Keys.TryGetValue(name,out key), "Unsupported key.");
            Require(modifier == 0 || name == "left" || name == "right" || name == "home" || name == "end",
                "Unsupported shortcut.");
        }
        int flags = key>=33 && key<=46 ? 1 : 0;
        var down = Keyboard(key,0,flags);
        var up = Keyboard(key,0,flags|2);
        return modifier == 0 ? new [] { down, up }
                             : new [] { Keyboard(modifier,0,0), down, up, Keyboard(modifier,0,2) };
    }

    static Input Pointer(int flags, int x, int y, int data)
    {
        return new Input { Data=new Payload { Mouse=new Mouse { Flags=flags, X=x, Y=y, Data=data } } };
    }

    static void Send(IntPtr h, Target t, Rect r, System.Threading.CancellationToken token, Input[] events)
    {
        Check(h,t,r);
        foreach (int vk in new int[] {1,2,4,16,17,18,91,92})
            Require(GetAsyncKeyState(vk)>=0, "Release modifiers and mouse buttons before Drive.");
        Require(GetForegroundWindow()==h, "The selected window lost focus.");
        token.ThrowIfCancellationRequested();
        Require(SendInput((uint)events.Length, events, Marshal.SizeOf(typeof(Input)))==events.Length,
            "Windows rejected input or accepted only part of it. Check the target before retrying.");
    }

    /// Consumes one captured frame per approved action. Coordinates are physical window pixels.
    /// Background type replaces only the unique writable edit at the approved point. Drive type inserts Unicode at the caret.
    public static string Execute(long hwnd, string mode, string op, int x, int y, string text, int amount, System.Threading.CancellationToken token)
    {
        using (new Pixels())
        {
            Require(mode=="Background" || mode=="Drive", "Live control is disabled.");
            Require(op=="click" || op=="scroll" || op=="type" || op=="key", "Unsupported operation.");
            if (op=="scroll") Require(amount!=0 && amount>=-20 && amount<=20, "Invalid scroll amount.");
            if (op=="type")
            {
                Require(!String.IsNullOrEmpty(text) && text.Length<=2000, "Invalid text length.");
                foreach (char c in text) Require(!Char.IsControl(c), "Send control keys separately.");
            }
            if (op=="key") Require(mode=="Drive", "Keys require Drive mode.");
            var stroke = op=="key" ? KeyStroke(text) : null;
            var h = new IntPtr(hwnd);
            Target t = Lookup(h);
            Rect r = Current(h,t,true);
            bool mouse = op=="click" || op=="scroll";
            if (mouse || (mode=="Background" && op=="type")) Require(x>=0 && y>=0 && x<r.Right-r.Left && y<r.Bottom-r.Top, "Point outside selected window.");
            var p = new Point(r.Left+x, r.Top+y);
            if (mode=="Background") return Background(h,t,r,op,p,text,amount,token);

            token.ThrowIfCancellationRequested();
            if (GetForegroundWindow()!=h) Require(SetForegroundWindow(h), "Bring the selected window to the front.");
            if (mouse)
            {
                int dx=p.X-GetSystemMetrics(76), dy=p.Y-GetSystemMetrics(77);
                int w=GetSystemMetrics(78), ht=GetSystemMetrics(79);
                Require(dx>=0 && dx<w && dy>=0 && dy<ht && GetAncestor(WindowFromPoint(p),2)==h,
                    "The point is off screen or covered by another window.");
                int nx=(int)((dx+0.5)*65536/w), ny=(int)((dy+0.5)*65536/ht);
                Send(h,t,r,token,new [] {Pointer(0xC001,nx,ny,0)});
                Point cursor;
                Require(GetCursorPos(out cursor) && cursor==p && GetAncestor(WindowFromPoint(p),2)==h,
                    "The pointer moved or another window covered this point.");
                Send(h,t,r,token,op=="click" ? new [] {Pointer(2,0,0,0),Pointer(4,0,0,0)}
                    : new [] {Pointer(0x0800,0,0,amount*120)});
            }
            else
            {
                var focus = Focus(AutomationElement.FromHandle(h));
                Require(focus.Current.HasKeyboardFocus && !focus.Current.IsPassword, "Focus changed or protected.");
                if (op=="key")
                {
                    Send(h,t,r,token,stroke);
                }
                else
                {
                    var events = new List<Input>();
                    foreach (char c in text)
                    {
                        events.Add(Keyboard(0,c,4));
                        events.Add(Keyboard(0,c,6));
                    }
                    Send(h,t,r,token,events.ToArray());
                }
            }
            return "Sent " + op + " to selected window.";
        }
    }
    [DllImport("user32")] static extern bool GetCursorPos(out Point p);
}
