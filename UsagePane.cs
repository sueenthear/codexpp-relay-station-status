using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

internal sealed class UsagePane : IDisposable
{
    private const string Page = "https://relay-usage.invalid/usage-page.html";
    private readonly string profile;
    private readonly Action<string> send;
    private readonly TextBlock status;
    private WebView2CompositionControl web;
    private bool initialized, initializing, disposed;
    private int tab;
    private bool dark;

    public Grid View { get; private set; }

    public UsagePane(string profile, Action<string> send)
    {
        this.profile = profile;
        this.send = send;
        View = new Grid();
        status = new TextBlock { Text = "正在读取用量…", Margin = new Thickness(18) };
        View.Children.Add(status);
    }

    public void Show(int selectedTab, bool darkTheme)
    {
        tab = selectedTab;
        dark = darkTheme;
        if (initialized)
        {
            Navigate();
            return;
        }
        if (initializing || string.IsNullOrEmpty(profile)) return;
        initializing = true;
        View.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Initialize));
    }

    private async void Initialize()
    {
        if (disposed) return;
        try
        {
            web = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Transparent };
            View.Children.Insert(0, web);
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(profile, "usage-webview"));
            if (disposed) return;
            await web.EnsureCoreWebView2Async(environment);
            if (disposed) return;
            var core = web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(
                "document.addEventListener('DOMContentLoaded',()=>document.documentElement.classList.add('" +
                (dark ? "dark" : "light") + "'));");
            if (disposed) return;
            core.SetVirtualHostNameToFolderMapping("relay-usage.invalid",
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usage-web"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (sender, args) =>
            {
                args.Cancel = !IsLocalPage(args.Uri);
            };
            core.NewWindowRequested += (sender, args) => { args.Handled = true; };
            core.WebMessageReceived += (sender, args) =>
            {
                if (IsLocalPage(args.Source)) send(args.WebMessageAsJson);
            };
            core.NavigationCompleted += (sender, args) =>
            {
                if (args.IsSuccess) UpdateTheme();
                else if (!disposed) { status.Text = "用量页面加载失败。"; status.Visibility = Visibility.Visible; }
            };
            initialized = true;
            status.Visibility = Visibility.Collapsed;
            Navigate();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("Usage WebView: " + error);
            if (!disposed) status.Text = "无法加载用量页面。";
        }
    }

    private static bool IsLocalPage(string uri)
    {
        return uri == Page || uri.StartsWith(Page + "#", StringComparison.Ordinal);
    }

    private void Navigate()
    {
        var address = Page + (tab == 2 ? "#requests" : "#usage");
        // Uri equality ignores fragments, including changes to the WebView Source dependency property.
        var core = web.CoreWebView2;
        if (!string.Equals(core.Source, address, StringComparison.Ordinal))
            core.Navigate(address);
        UpdateTheme();
    }

    public void UpdateTheme()
    {
        if (initialized && !disposed)
            web.CoreWebView2.PostWebMessageAsJson(dark ? "{\"type\":\"theme\",\"dark\":true}" : "{\"type\":\"theme\",\"dark\":false}");
    }

    public void Reply(string json)
    {
        if (initialized && !disposed) web.CoreWebView2.PostWebMessageAsJson(json);
    }

    public void Dispose()
    {
        disposed = true;
        if (web != null) web.Dispose();
    }
}
