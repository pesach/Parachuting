using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;

public static partial class Desktop
{
    // Both UI Automation and PrintWindow use physical screen pixels here.
    // Do not ask a provider for the name, value or text of a password control.
    static List<Rectangle> PasswordBounds(IntPtr h, Rect frame)
    {
        var result=new List<Rectangle>();
        var root=AutomationElement.FromHandle(h);
        var fields=root.FindAll(TreeScope.Subtree,new PropertyCondition(AutomationElement.IsPasswordProperty,true));
        foreach(AutomationElement field in fields)
        {
            var box=field.Current.BoundingRectangle;
            // Collapsed WPF controls remain in the automation tree with no pixels.
            // Never exempt a focused field or a visible field with missing geometry.
            bool outside=box.IsEmpty || box.Width<=0 || box.Height<=0 ||
                box.Right<=frame.Left || box.Left>=frame.Right || box.Bottom<=frame.Top || box.Top>=frame.Bottom;
            if(outside && field.Current.IsOffscreen && !field.Current.HasKeyboardFocus) continue;
            double left=Math.Max(frame.Left,Math.Floor(box.Left));
            double top=Math.Max(frame.Top,Math.Floor(box.Top));
            double right=Math.Min(frame.Right,Math.Ceiling(box.Right));
            double bottom=Math.Min(frame.Bottom,Math.Ceiling(box.Bottom));
            Require(!box.IsEmpty && box.Width>0 && box.Height>0 && left<right && top<bottom,
                "Cannot locate a protected field. Close the password form and try again.");
            result.Add(Rectangle.FromLTRB((int)left,(int)top,(int)right,(int)bottom));
        }
        return result;
    }

    static void MaskPasswords(Bitmap bitmap, Rect frame, List<Rectangle> fields)
    {
        if(fields.Count==0) return;
        using(var graphics=Graphics.FromImage(bitmap))
            foreach(var field in fields)
                graphics.FillRectangle(Brushes.Black,field.Left-frame.Left,field.Top-frame.Top,field.Width,field.Height);
    }

    static void RequirePublicPoint(IEnumerable<Rectangle> fields, Point point)
    {
        foreach(var field in fields)
            Require(!field.Contains(point),"Password controls are excluded.");
    }

    delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, ref Rect bounds, IntPtr data);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);

    // Absolute mouse coordinates depend on the whole desktop, including screens
    // that do not contain the selected window. Compare handles and geometry.
    static Dictionary<IntPtr,Rect> Displays()
    {
        var layout=new Dictionary<IntPtr,Rect>();
        bool success=EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,
            delegate(IntPtr monitor,IntPtr dc,ref Rect bounds,IntPtr data) {
                layout[monitor]=bounds;
                return true;
            },IntPtr.Zero);
        Require(success && layout.Count>0,"Cannot verify the display layout.");
        return layout;
    }

    static void CheckDisplays(Dictionary<IntPtr,Rect> reviewed)
    {
        const string error="Display layout changed. Review a fresh capture.";
        var current=Displays();
        Require(reviewed!=null && current.Count==reviewed.Count,error);
        foreach(var item in current)
        {
            Rect previous;
            Require(reviewed.TryGetValue(item.Key,out previous) && previous.Equals(item.Value),error);
        }
    }
}
