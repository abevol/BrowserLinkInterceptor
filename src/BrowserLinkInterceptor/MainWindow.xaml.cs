using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BrowserLinkInterceptor.Models;
using BrowserLinkInterceptor.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;

namespace BrowserLinkInterceptor;

public partial class MainWindow : Window
{
    private readonly DefaultBrowserRegistrar _registrar = new();
    private readonly ObservableCollection<InterceptedLinkItem> _history = new();
    private readonly DispatcherTimer _copyFeedbackTimer;

    private InterceptedLinkItem? _currentItem;
    private bool _userTopmostPreference;
    private bool _isUpdatingSelection;

    private static readonly Brush GreenDotBrush = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
    private static readonly Brush AmberDotBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06));
    private static readonly Brush BlueDotBrush = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
    private static readonly Brush SuccessTextBrush = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
    private static readonly Brush ErrorTextBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));

    public MainWindow()
    {
        InitializeComponent();

        HistoryListBox.ItemsSource = _history;

        _copyFeedbackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _copyFeedbackTimer.Tick += CopyFeedbackTimer_Tick;

        PreviewKeyDown += MainWindow_PreviewKeyDown;

        RefreshDefaultBrowserStatus();
        UpdateCurrentLinkDisplay(null);
        UpdateHistoryHeader();
    }

    public void HandleIncomingLink(string? url)
    {
        if (!string.IsNullOrEmpty(url))
        {
            var item = InterceptedLinkItem.Create(url);
            _history.Insert(0, item);

            _isUpdatingSelection = true;
            try
            {
                HistoryListBox.SelectedItem = item;
            }
            finally
            {
                _isUpdatingSelection = false;
            }

            UpdateCurrentLinkDisplay(item);
            UpdateHistoryHeader();
            ResetCopyButtonVisual();
        }

        BringWindowToFront();
    }

    private void BringWindowToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Show();
        Activate();

        // 短暂置顶脉冲确保从其他进程调起时窗口能可靠浮现到前台，同时不破坏用户的置顶选项
        Topmost = true;
        Topmost = _userTopmostPreference;
    }

    private void RefreshDefaultBrowserStatus()
    {
        try
        {
            var status = _registrar.GetStatus();

            if (status.IsFullyDefault && status.IsExecutablePathCurrent)
            {
                StatusIndicatorDot.Fill = GreenDotBrush;
                StatusTitleText.Text = "已设为系统默认浏览器";
                StatusDetailText.Text = "HTTP 与 HTTPS 链接均将由本程序拦截并完整显示，不会打开任何其他浏览器。";
                StatusGuidanceText.Visibility = Visibility.Collapsed;
                SetDefaultBrowserButton.Content = "重新注册 / 确认设置";
            }
            else if (status.IsFullyDefault && !status.IsExecutablePathCurrent)
            {
                StatusIndicatorDot.Fill = AmberDotBrush;
                StatusTitleText.Text = "默认浏览器已指向本程序，但注册路径已变更";
                StatusDetailText.Text = $"已注册路径：{status.RegisteredExecutablePath ?? "(未知)"}。建议点击右侧按钮更新为当前程序路径。";
                StatusGuidanceText.Visibility = Visibility.Collapsed;
                SetDefaultBrowserButton.Content = "更新路径注册";
            }
            else if (status.IsHttpDefault || status.IsHttpsDefault)
            {
                StatusIndicatorDot.Fill = AmberDotBrush;
                StatusTitleText.Text = "仅部分协议设为默认浏览器";
                StatusDetailText.Text = $"当前默认 — HTTP：{FormatFriendly(status.CurrentHttpFriendlyName)} · HTTPS：{FormatFriendly(status.CurrentHttpsFriendlyName)}";
                StatusGuidanceText.Text = "请在 Windows 设置的默认应用中将「浏览器链接拦截器」设为默认值，以同时拦截 HTTP 与 HTTPS。";
                StatusGuidanceText.Visibility = Visibility.Visible;
                SetDefaultBrowserButton.Content = "设为系统默认浏览器";
            }
            else if (status.IsRegistered)
            {
                StatusIndicatorDot.Fill = BlueDotBrush;
                StatusTitleText.Text = "已注册到系统，尚未设为默认浏览器";
                StatusDetailText.Text = $"当前系统默认 — HTTP：{FormatFriendly(status.CurrentHttpFriendlyName)} · HTTPS：{FormatFriendly(status.CurrentHttpsFriendlyName)}";
                StatusGuidanceText.Text = "点击「设为系统默认浏览器」后，在打开的 Windows 设置页面中点击「设为默认值」。";
                StatusGuidanceText.Visibility = Visibility.Visible;
                SetDefaultBrowserButton.Content = "设为系统默认浏览器";
            }
            else
            {
                StatusIndicatorDot.Fill = AmberDotBrush;
                StatusTitleText.Text = "尚未设为系统默认浏览器";
                StatusDetailText.Text = $"当前系统默认 — HTTP：{FormatFriendly(status.CurrentHttpFriendlyName)} · HTTPS：{FormatFriendly(status.CurrentHttpsFriendlyName)}";
                StatusGuidanceText.Visibility = Visibility.Collapsed;
                SetDefaultBrowserButton.Content = "设为系统默认浏览器";
            }

            UnregisterButton.IsEnabled = status.IsRegistered;
        }
        catch (Exception ex)
        {
            StatusIndicatorDot.Fill = AmberDotBrush;
            StatusTitleText.Text = "读取默认浏览器状态失败";
            StatusDetailText.Text = ex.Message;
            StatusGuidanceText.Visibility = Visibility.Collapsed;
        }
    }

    private static string FormatFriendly(string? name)
        => string.IsNullOrWhiteSpace(name) ? "未设置" : name;

    private void UpdateCurrentLinkDisplay(InterceptedLinkItem? item)
    {
        _currentItem = item;

        if (item is null)
        {
            FullUrlTextBox.Text = string.Empty;
            EmptyStateOverlay.Visibility = Visibility.Visible;
            MetadataPanel.Visibility = Visibility.Collapsed;
            CopyUrlButton.IsEnabled = false;
            SelectAllButton.IsEnabled = false;
            ClearCurrentButton.IsEnabled = false;
            CopyFeedbackText.Text = string.Empty;
            ResetCopyButtonVisual();
            return;
        }

        FullUrlTextBox.Text = item.RawUrl;
        EmptyStateOverlay.Visibility = Visibility.Collapsed;

        SchemePillText.Text = item.Scheme.ToUpperInvariant();
        HostPillText.Text = item.Host;
        LengthPillText.Text = $"长度：{item.Length} 字符";
        TimePillText.Text = $"时间：{item.CapturedAtText}";
        MetadataPanel.Visibility = Visibility.Visible;

        CopyUrlButton.IsEnabled = true;
        SelectAllButton.IsEnabled = true;
        ClearCurrentButton.IsEnabled = true;
    }

    private void UpdateHistoryHeader()
    {
        HistoryHeaderText.Text = $"本次会话拦截记录 ({_history.Count})";
        ClearHistoryButton.IsEnabled = _history.Count > 0;
    }

    private void CopyTextAndShowFeedback(string text, bool updatePrimaryButton)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (ClipboardHelper.TrySetText(text, hwnd, out var error))
        {
            CopyFeedbackText.Foreground = SuccessTextBrush;
            CopyFeedbackText.Text = $"已完整复制 {text.Length} 个字符到剪贴板";

            if (updatePrimaryButton)
            {
                CopyUrlButton.Content = "✓ 已复制到剪贴板";
                CopyUrlButton.Style = (Style)FindResource("SuccessButtonStyle");
            }

            _copyFeedbackTimer.Stop();
            _copyFeedbackTimer.Start();
        }
        else
        {
            CopyFeedbackText.Foreground = ErrorTextBrush;
            CopyFeedbackText.Text = error ?? "复制失败";
        }
    }

    private void ResetCopyButtonVisual()
    {
        _copyFeedbackTimer.Stop();
        CopyUrlButton.Content = "复制到剪贴板";
        CopyUrlButton.Style = (Style)FindResource("PrimaryButtonStyle");
    }

    private void CopyFeedbackTimer_Tick(object? sender, EventArgs e)
    {
        ResetCopyButtonVisual();
    }

    private void Window_Activated(object? sender, EventArgs e)
    {
        RefreshDefaultBrowserStatus();
    }

    private void SetDefaultBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _registrar.Register();
            RefreshDefaultBrowserStatus();

            StatusGuidanceText.Text = "已在系统中完成注册，请在弹出的 Windows「默认应用」设置中点击「设为默认值」。";
            StatusGuidanceText.Visibility = Visibility.Visible;

            DefaultBrowserRegistrar.OpenWindowsDefaultAppsSettings(targetThisApp: true);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"注册默认浏览器或打开系统设置时出错：\n{ex.Message}",
                "操作失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OpenSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var status = _registrar.GetStatus();
            DefaultBrowserRegistrar.OpenWindowsDefaultAppsSettings(targetThisApp: status.IsRegistered);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"无法打开 Windows 默认应用设置：\n{ex.Message}",
                "打开失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void UnregisterButton_Click(object sender, RoutedEventArgs e)
    {
        var status = _registrar.GetStatus();
        var extraWarning = (status.IsHttpDefault || status.IsHttpsDefault)
            ? "\n\n注意：当前系统默认浏览器仍指向本程序。取消注册前或之后，请务必在 Windows 设置中先将默认浏览器切换回您常用浏览器，否则点击链接时系统可能会提示选择应用。"
            : string.Empty;

        var result = System.Windows.MessageBox.Show(
            this,
            $"确定要从当前用户的 Windows 注册表中移除「浏览器链接拦截器」的浏览器注册信息吗？{extraWarning}",
            "确认取消注册",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            _registrar.Unregister();
            RefreshDefaultBrowserStatus();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"取消注册时出错：\n{ex.Message}",
                "操作失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void TopmostCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _userTopmostPreference = TopmostCheckBox.IsChecked == true;
        Topmost = _userTopmostPreference;
    }

    private void CopyUrlButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentItem is null)
        {
            return;
        }

        CopyTextAndShowFeedback(_currentItem.RawUrl, updatePrimaryButton: true);
    }

    private void SelectAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentItem is null)
        {
            return;
        }

        FullUrlTextBox.Focus();
        FullUrlTextBox.SelectAll();
    }

    private void ClearCurrentButton_Click(object sender, RoutedEventArgs e)
    {
        _isUpdatingSelection = true;
        try
        {
            HistoryListBox.SelectedItem = null;
        }
        finally
        {
            _isUpdatingSelection = false;
        }

        UpdateCurrentLinkDisplay(null);
    }

    private void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        UpdateCurrentLinkDisplay(null);
        UpdateHistoryHeader();
    }

    private void HistoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSelection)
        {
            return;
        }

        if (HistoryListBox.SelectedItem is InterceptedLinkItem selected)
        {
            ResetCopyButtonVisual();
            UpdateCurrentLinkDisplay(selected);
        }
    }

    private void HistoryCopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: InterceptedLinkItem item })
        {
            CopyTextAndShowFeedback(item.RawUrl, updatePrimaryButton: item.Id == _currentItem?.Id);
        }
    }

    private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && _currentItem is not null)
        {
            // 若用户在文本框中仅选中了部分片段，则保留系统默认局部复制行为
            if (FullUrlTextBox.IsKeyboardFocusWithin && FullUrlTextBox.SelectionLength > 0)
            {
                return;
            }

            CopyTextAndShowFeedback(_currentItem.RawUrl, updatePrimaryButton: true);
            e.Handled = true;
        }
    }
}
