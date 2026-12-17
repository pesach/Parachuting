using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Program
{
    sealed class NumberedControl
    {
        internal int Index;
        internal int X;
        internal int Y;
        internal string Label;
    }

    sealed class NumberedSnapshot
    {
        internal long Window;
        internal object Identity;
        internal string Frame;
        internal DateTime CreatedUtc;
        internal List<NumberedControl> Items;
    }

    NumberedSnapshot numberedTarget;

    static readonly Dictionary<string, string> LocalShortcutAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        {"select all", "ctrl+a"},
        {"page down", "pagedown"},
        {"page up", "pageup"},
        {"previous tab", "shift+tab"},
        {"prev tab", "shift+tab"},
        {"scroll to top", "ctrl+home"},
        {"go home", "ctrl+home"},
        {"scroll to bottom", "ctrl+end"}
    };

    static readonly HashSet<string> AllowedLocalKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "tab", "enter", "return", "escape", "esc", "space",
        "pageup", "pagedown", "end", "home", "left", "up", "right", "down",
        "backspace", "delete",
        "ctrl+a", "ctrl+left", "ctrl+right", "ctrl+home", "ctrl+end",
        "shift+tab", "shift+left", "shift+right", "shift+home", "shift+end"
    };

    static bool IsShowNumbersCommand(string request)
    {
        string text = (request ?? "").Trim().TrimEnd('.', '!');
        return Regex.IsMatch(text, @"\A(?i:(?:show|display)\s+numbers|number\s+(?:buttons|controls)|label\s+(?:buttons|controls))\z");
    }

    static bool IsNumberedClickCommand(string request)
    {
        string text = (request ?? "").Trim().TrimEnd('.', '!');
        return Regex.IsMatch(text, @"\A(?i:(double)\s+)?(?i:click|press)\s+#?\d{1,2}\z");
    }

    static bool IsLocalCommand(string request)
    {
        if (IsShowNumbersCommand(request) || IsNumberedClickCommand(request)) return true;
        string err;
        Plan unused;
        return TryParseLocalCommand(request, "Drive", 100, 100, out unused, out err) || err != null;
    }

    static string NormalizeShortcut(string raw)
    {
        string norm = Regex.Replace((raw ?? "").Trim().ToLowerInvariant(), @"\s*\+\s*", "+");
        norm = norm.Replace("primary+", "ctrl+").Replace("control+", "ctrl+");
        return norm;
    }

    bool TryResolveNumberedClick(string request, long hwnd, string taskMode, string currentJpeg, out Plan plan, out NumberedControl matchedItem, out string error)
    {
        plan = null;
        matchedItem = null;
        error = null;
        string text = (request ?? "").Trim().TrimEnd('.', '!');
        var match = Regex.Match(text, @"\A(?i:(double)\s+)?(?i:click|press)\s+#?(\d{1,2})\z");
        if (!match.Success) return false;
        bool isDouble = match.Groups[1].Success;
        int index;
        if (!Int32.TryParse(match.Groups[2].Value, out index) || index < 1)
        {
            error = "Choose a button number starting at 1.";
            return true;
        }
        var snap = numberedTarget;
        if (snap == null || snap.Window != hwnd || snap.Identity != Desktop.Identity(hwnd) ||
            (DateTime.UtcNow - snap.CreatedUtc) > TimeSpan.FromMinutes(2))
        {
            numberedTarget = null;
            error = "Run \"show numbers\" on this window first.";
            return true;
        }
        if (index > snap.Items.Count)
        {
            error = "Button #" + index + " is not in this window (1–" + snap.Items.Count + ").";
            return true;
        }
        if (isDouble && taskMode == "Background")
        {
            error = "Double-click requires Drive or Preview mode.";
            return true;
        }
        var item = snap.Items[index - 1];
        if (!Desktop.Matches(snap.Frame, currentJpeg, item.X, item.Y, true))
        {
            numberedTarget = null;
            error = "Window changed since \"show numbers\". Run \"show numbers\" again.";
            return true;
        }
        matchedItem = item;
        plan = new Plan { op = isDouble ? "double" : "click", x = item.X, y = item.Y, text = "" };
        return true;
    }

    static void VerifyNumberedControlUnchanged(long hwnd, NumberedControl item)
    {
        string labels = Desktop.Inspect(hwnd, true);
        var current = ParseNumberedControls(labels);
        if (item.Index < 1 || item.Index > current.Count)
            throw new InvalidOperationException("Numbered button changed. Run \"show numbers\" again.");
        var now = current[item.Index - 1];
        if (!String.Equals(now.Label, item.Label, StringComparison.Ordinal) ||
            Math.Abs(now.X - item.X) > 1 || Math.Abs(now.Y - item.Y) > 1)
            throw new InvalidOperationException("Numbered button changed. Run \"show numbers\" again.");
    }

    static bool TryParseLocalCommand(string request, string taskMode, int frameW, int frameH, out Plan plan, out string error)
    {
        plan = null;
        error = null;
        string text = (request ?? "").Trim().TrimEnd('.', '!');
        if (text.Length == 0) return false;

        var scroll = Regex.Match(text, @"\A(?i:scroll)\s+(?i:(up|down|left|right))(?:\s+(?i:(a\s+bit|a\s+lot|\d{1,4})))?\z");
        if (scroll.Success)
        {
            string dir = scroll.Groups[1].Value.ToLowerInvariant();
            string mod = scroll.Groups[2].Value.ToLowerInvariant();
            int steps = 3;
            if (mod == "a bit") steps = 1;
            else if (mod == "a lot") steps = 6;
            else if (mod.Length > 0)
            {
                int val;
                if (Int32.TryParse(mod, out val))
                    steps = val >= 100 ? Math.Max(1, Math.Min(20, (int)Math.Round(val / 100.0))) : Math.Max(1, Math.Min(20, val));
            }
            bool horizontal = dir == "left" || dir == "right";
            int signed = (dir == "up" || dir == "right") ? steps : -steps;
            plan = new Plan {
                op = horizontal ? "hscroll" : "scroll",
                x = Math.Max(1, frameW / 2),
                y = Math.Max(1, frameH / 2),
                amount = signed,
                text = ""
            };
            return true;
        }

        string shortcut;
        if (!LocalShortcutAliases.TryGetValue(text, out shortcut))
        {
            var press = Regex.Match(text, @"\A(?i:press)\s+([a-zA-Z0-9+\s]{1,30})\z");
            if (!press.Success) return false;
            string candidate = NormalizeShortcut(press.Groups[1].Value);
            if (!AllowedLocalKeys.Contains(candidate)) return false;
            shortcut = candidate;
        }

        if (taskMode == "Background")
        {
            error = "Shortcuts like \"" + shortcut + "\" require Drive or Preview mode.";
            return false;
        }
        plan = new Plan { op = "key", text = shortcut };
        return true;
    }

    static List<NumberedControl> ParseNumberedControls(string labels, int maxItems = 30)
    {
        var items = new List<NumberedControl>();
        if (String.IsNullOrWhiteSpace(labels)) return items;
        foreach (var raw in labels.Split('\n'))
        {
            var m = Regex.Match(raw, @"\((\d+),(\d+)\)\s+(.+?)\s*\z");
            if (!m.Success) continue;
            int x, y;
            if (!Int32.TryParse(m.Groups[1].Value, out x) || !Int32.TryParse(m.Groups[2].Value, out y)) continue;
            items.Add(new NumberedControl { Index = items.Count + 1, X = x, Y = y, Label = m.Groups[3].Value });
            if (items.Count >= maxItems) break;
        }
        return items;
    }

    static BitmapSource NumberedPicture(string jpeg, List<NumberedControl> items)
    {
        var bmp = new BitmapImage();
        using (var ms = new MemoryStream(Convert.FromBase64String(jpeg)))
        {
            bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit();
        }
        var v = new DrawingVisual();
        using (var g = v.RenderOpen())
        {
            g.DrawImage(bmp, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
            var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var bg = new SolidColorBrush(Color.FromRgb(22, 24, 29));
            var border = new Pen(Brushes.White, 2);
            foreach (var item in items)
            {
                var label = new FormattedText(item.Index.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, typeface, 13, Brushes.White, 1.0);
                double w = Math.Max(22, label.Width + 10);
                double h = 20;
                double left = Math.Max(2, Math.Min(bmp.PixelWidth - w - 2, item.X - w / 2));
                double top = Math.Max(2, Math.Min(bmp.PixelHeight - h - 2, item.Y - h / 2));
                g.DrawRoundedRectangle(bg, border, new Rect(left, top, w, h), 5, 5);
                g.DrawText(label, new Point(left + (w - label.Width) / 2, top + (h - label.Height) / 2));
            }
        }
        var image = new RenderTargetBitmap(bmp.PixelWidth, bmp.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(v);
        return image;
    }

    async Task<bool> ShowNumberedPreview(long hwnd, string title, string jpeg, CancellationToken token)
    {
        numberedTarget = null;
        var identity = Desktop.Identity(hwnd);
        string labels = await Task.Run(() => Desktop.Inspect(hwnd, true), token);
        token.ThrowIfCancellationRequested();
        var items = ParseNumberedControls(labels);
        if (items.Count == 0)
        {
            Status("No accessible buttons found to number in this window.");
            return false;
        }
        numberedTarget = new NumberedSnapshot { Window = hwnd, Identity = identity, Frame = jpeg, CreatedUtc = DateTime.UtcNow, Items = items };
        if (!win.IsVisible) Show();
        Get<StackPanel>("Inputs").Visibility = Visibility.Collapsed;
        Label("Numbers", "#28A578");
        Get<Image>("Shot").MaxHeight = 270;
        Get<ScrollViewer>("Zoom").HorizontalScrollBarVisibility = Get<ScrollViewer>("Zoom").VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Get<Image>("Shot").Source = NumberedPicture(jpeg, items);
        var summary = new List<string>();
        foreach (var item in items)
            summary.Add(item.Index + ". " + item.Label);
        Get<TextBlock>("Action").Text = "Numbered buttons in " + title + " (type \"click <number>\" next):\n" + String.Join(" · ", summary);
        Get<StackPanel>("ChoiceButtons").Visibility = Visibility.Collapsed;
        Btn("Allow").Visibility = Visibility.Visible;
        Get<StackPanel>("Review").Visibility = Visibility.Visible;
        Btn("Allow").Content = "Back to request";
        Status("Say or type \"click 1\"–\"click " + items.Count + "\". No input was sent.");
        approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using (token.Register(() => approval.TrySetCanceled(token)))
                await approval.Task;
        }
        finally
        {
            Get<StackPanel>("Review").Visibility = Visibility.Collapsed;
            Get<StackPanel>("Inputs").Visibility = Visibility.Visible;
            Get<Image>("Shot").Source = null;
        }
        return true;
    }
}
