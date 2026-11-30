using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

internal static class DetailsWindow
{
    private static IntPtr ownerWindow;
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref NativePoint point);

    private const string Layout = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Width=""820"" Height=""550"" MinWidth=""540"" MinHeight=""300""
        WindowStyle=""None"" ResizeMode=""CanResize""
        AllowsTransparency=""True"" Background=""Transparent"" Topmost=""True"" ShowInTaskbar=""False"">
  <Border x:Name=""Surface"" BorderThickness=""1"" CornerRadius=""8"">
    <Grid x:Name=""Shell"">
      <Button x:Name=""CloseButton"" HorizontalAlignment=""Right"" VerticalAlignment=""Top""
              Width=""27"" Height=""27"" Margin=""0,8,8,0"" Background=""Transparent"" BorderThickness=""0"" Cursor=""Hand"">
        <Viewbox Width=""14"" Height=""14"">
          <Path Data=""M 6 6 L 18 18 M 18 6 L 6 18"" StrokeThickness=""1.8""
                Stroke=""{Binding Foreground, RelativeSource={RelativeSource AncestorType=Button}}""/>
        </Viewbox>
      </Button>
    </Grid>
  </Border>
</Window>";

    [STAThread]
    private static void Main(string[] args)
    {
        Console.SetIn(new StreamReader(Console.OpenStandardInput(), Encoding.UTF8));
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        ownerWindow = GetForegroundWindow();
        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        bool dark = args.Length > 0 && args[0] == "dark";
        var window = (Window)XamlReader.Parse(Layout);
        var surface = (Border)window.FindName("Surface");
        var closeButton = (Button)window.FindName("CloseButton");
        var shell = (Grid)window.FindName("Shell");

        AutomationProperties.SetName(window, "\u4e2d\u8f6c\u7ad9");
        AutomationProperties.SetName(closeButton, "\u5173\u95ed");
        surface.Background = Brush(dark ? "#DB24252B" : "#DCF8F9FC");
        surface.BorderBrush = Brush(dark ? "#4CFFFFFF" : "#500F172A");
        closeButton.Foreground = Brush(dark ? "#FFF4F4F5" : "#FF20242C");
        var panel = new SupplierPanel(dark, args.Length > 1 ? args[1] : "", surface,
            window, args.Length > 2 ? args[2] : "");
        shell.Children.Insert(0, panel.View);
        var closeWhenOutside = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        bool anchorHovered = true;
        bool panelHovered = false;
        Action scheduleClose = () =>
        {
            closeWhenOutside.Stop();
            if (anchorHovered || panelHovered) return;
            closeWhenOutside.Start();
        };
        closeWhenOutside.Tick += (sender, input) =>
        {
            closeWhenOutside.Stop();
            if (!anchorHovered && !panelHovered) HideOrClose(window, panel);
        };
        window.MouseEnter += (sender, input) =>
        {
            panelHovered = true;
            closeWhenOutside.Stop();
        };
        window.MouseLeave += (sender, input) =>
        {
            panelHovered = false;
            scheduleClose();
        };
        window.Deactivated += (sender, input) => HideOrClose(window, panel);

        surface.MouseLeftButtonDown += (sender, input) =>
        {
            if (input.LeftButton == MouseButtonState.Pressed &&
                (input.OriginalSource == surface || input.OriginalSource == shell))
                window.DragMove();
        };
        panel.DragArea.MouseLeftButtonDown += (sender, input) =>
        {
            if (!input.Handled && input.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };
        closeButton.Click += (sender, input) => HideOrClose(window, panel);
        window.PreviewKeyDown += (sender, input) =>
        {
            if (input.Key == Key.Escape)
                HideOrClose(window, panel);
        };
        window.SourceInitialized += (sender, input) =>
        {
            panel.RestoreSize();
            PositionAtCursor(window);
            var source = (HwndSource)PresentationSource.FromVisual(window);
            source.AddHook(delegate(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
            {
                const int nonClientHitTest = 0x0084;
                if (message != nonClientHitTest)
                    return IntPtr.Zero;

                var packed = lParam.ToInt64();
                var point = window.PointFromScreen(new Point((short)packed, (short)(packed >> 16)));
                int edge = ResizeEdge(point, window.ActualWidth, window.ActualHeight);
                handled = edge != 0;
                return new IntPtr(edge);
            });
        };
        window.ContentRendered += (sender, input) =>
        {
            Console.Out.WriteLine("ready");
            Console.Out.Flush();
        };
        window.Closed += (sender, input) =>
        {
            closeWhenOutside.Stop();
            panel.Dispose();
        };

        Task.Run(() => ReadCommands(window, panel, message =>
        {
            anchorHovered = message.hovered;
            if (message.hovered && message.anchor != null && message.viewport != null)
                PositionAtAnchor(window, message.anchor.bottom, message.viewport.scale);
            if (anchorHovered) closeWhenOutside.Stop();
            else scheduleClose();
        }));
        application.Run(window);
    }

    private static Brush Brush(string hex)
    {
        return (Brush)new BrushConverter().ConvertFromString(hex);
    }

    private static void HideOrClose(Window window, SupplierPanel panel)
    {
        if (panel.CacheUiEnabled) window.Hide();
        else window.Close();
    }

    private static void ShowAtCursor(Window window)
    {
        PositionAtCursor(window);
        window.Show();
        window.Activate();
    }

    private static int ResizeEdge(Point point, double width, double height)
    {
        const double grip = 7;
        if (point.X < 0 || point.X >= width || point.Y < 0 || point.Y >= height)
            return 0;

        bool left = point.X < grip;
        bool right = point.X >= width - grip;
        if (point.Y < grip)
            return left ? 13 : right ? 14 : 12; // HTTOPLEFT, HTTOPRIGHT, HTTOP
        if (point.Y >= height - grip)
            return left ? 16 : right ? 17 : 15; // HTBOTTOMLEFT, HTBOTTOMRIGHT, HTBOTTOM
        return left ? 10 : right ? 11 : 0; // HTLEFT, HTRIGHT
    }

    private static void PositionAtCursor(Window window)
    {
        var position = System.Windows.Forms.Cursor.Position;
        var area = System.Windows.Forms.Screen.FromPoint(position).WorkingArea;
        var transform = PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice;
        var cursor = transform.Transform(new Point(position.X, position.Y));
        var upperLeft = transform.Transform(new Point(area.Left, area.Top));
        var lowerRight = transform.Transform(new Point(area.Right, area.Bottom));
        window.Left = Math.Max(upperLeft.X, Math.Min(cursor.X - window.Width / 2, lowerRight.X - window.Width));
        window.Top = Math.Max(upperLeft.Y, Math.Min(cursor.Y + 12, lowerRight.Y - window.Height));
    }

    private static void PositionAtAnchor(Window window, double anchorBottom, double scale)
    {
        NativeRect bounds;
        var origin = new NativePoint();
        if (ownerWindow == IntPtr.Zero || !GetWindowRect(ownerWindow, out bounds) ||
            !ClientToScreen(ownerWindow, ref origin))
        {
            PositionAtCursor(window);
            return;
        }

        if (scale <= 0) scale = 1;
        var transform = PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice;
        var right = transform.Transform(new Point(bounds.Right, bounds.Bottom));
        var top = transform.Transform(new Point(origin.X, origin.Y + anchorBottom * scale));
        window.Left = right.X - window.Width;
        window.Top = top.Y;
    }

    private static void ReadCommands(Window window, SupplierPanel panel, Action<SupplierPanel.Message> setAnchorHover)
    {
        // Pipe EOF closes the panel when Codex++ stops the background extension.
        try
        {
            string command;
            while ((command = Console.In.ReadLine()) != null)
            {
                var line = command;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    if (!panel.Receive(line, setAnchorHover)) return;
                    if (window.IsVisible) window.Activate();
                    else ShowAtCursor(window);
                }));
            }
        }
        catch (IOException) { }

        window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(window.Close));
    }
}
