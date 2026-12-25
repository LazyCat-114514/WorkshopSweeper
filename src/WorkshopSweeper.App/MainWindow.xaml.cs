using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WorkshopSweeper.App.Services;
using WorkshopSweeper.App.ViewModels;
using WorkshopSweeper.Core.Models;
using WorkshopSweeper.Core.Services;
using WorkshopSweeper.FolderPicker;

namespace WorkshopSweeper.App;

public partial class MainWindow : Window
{
    private readonly AppOptions _options;
    private readonly SettingsStore _settings;
    private readonly AppSettings _savedSettings;
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _toastTimer;
    private readonly Dictionary<OrphanMod, ModItemViewModel> _modelLookup = new();

    private string? _commandLineRoot;
    private string? _savedRoot;
    private CancellationTokenSource? _scanCts;
    private bool _isScanning;
    private bool _hasLoaded;
    private bool _isClosing;
    private bool _suppressRowClickOnUp;
    private int _toastVersion;

    public MainWindow(AppOptions options, SettingsStore settings)
    {
        _options = options;
        _settings = settings;
        _savedSettings = settings.Load();
        _commandLineRoot = string.IsNullOrWhiteSpace(options.SteamRoot) ? null : options.SteamRoot;
        _savedRoot = string.IsNullOrWhiteSpace(_savedSettings.CustomSteamRoot) ? null : _savedSettings.CustomSteamRoot;

        InitializeComponent();

        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.PropertyChanged += Vm_PropertyChanged;

        _toastTimer = new DispatcherTimer();
        _toastTimer.Tick += ToastTimer_Tick;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        UpdateWindowCorners();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_hasLoaded)
            return;
        _hasLoaded = true;

        StartSpinner(SpinnerRotate, 0.95);
        StartSpinner(BusySpinnerRotate, 0.8);
        UpdateWindowStateVisuals();
        await RescanAsync();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_vm.IsDeleting)
        {
            e.Cancel = true;
            ShowToast("正在移入回收站，请稍候完成后再关闭。", false);
            return;
        }

        _isClosing = true;
        _scanCts?.Cancel();
        _toastTimer.Stop();
        _vm.CloseConfirm();
        _vm.CloseInfo();
        _vm.CloseError();
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        UpdateWindowStateVisuals();
        UpdateWindowCorners();
    }

    private void UpdateWindowStateVisuals()
    {
        if (MaximizeGlyph == null || RestoreGlyph == null)
            return;
        var maximized = WindowState == WindowState.Maximized;
        MaximizeGlyph.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateWindowCorners()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
                return;
            // DWMWA_WINDOW_CORNER_PREFERENCE: round normally, do not round while maximized.
            var preference = WindowState == WindowState.Maximized ? 1 : 2;
            DwmSetWindowAttribute(hwnd, 33, ref preference, sizeof(int));
        }
        catch
        {
            // Older Windows versions do not support this attribute; square corners are fine.
        }
    }

    private void StartSpinner(RotateTransform transform, double seconds)
    {
        var animation = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(seconds)))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        transform.BeginAnimation(RotateTransform.AngleProperty, animation);
    }

    private string? EffectiveOverrideRoot => !string.IsNullOrWhiteSpace(_commandLineRoot) ? _commandLineRoot : _savedRoot;

    private async Task<bool> RescanAsync()
    {
        if (_isScanning || _vm.IsDeleting)
            return false;

        _isScanning = true;
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var token = _scanCts.Token;

        _vm.StartLoading("正在定位 Steam 库…");
        try
        {
            var overrideRoot = EffectiveOverrideRoot;
            var environment = await Task.Run(() => SteamDiscovery.Discover(overrideRoot), token);
            token.ThrowIfCancellationRequested();

            _vm.UpdateLoadingMessage("正在读取订阅缓存与工坊目录…");
            var scanner = new SteamScanner();
            var progress = new Progress<string>(message =>
            {
                if (!token.IsCancellationRequested)
                    _vm.UpdateLoadingMessage(message);
            });
            var result = await Task.Run(() => scanner.Scan(environment, progress, token), token);
            token.ThrowIfCancellationRequested();

            _vm.ApplyScan(environment, result);
            _settings.Log($"Scan complete: mode={(environment.IsCustomRoot ? "custom" : "auto")}; root={environment.PrimaryRoot}; libs={environment.Libraries.Count}; items={result.Items.Count}; warnings={result.Warnings.Count}; duration={result.Duration.TotalMilliseconds:0}ms");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            _settings.Log("Scan failed: " + ex);
            if (!_isClosing)
                _vm.ApplyScanFailure("扫描时发生错误：" + ex.Message);
            return false;
        }
        finally
        {
            _isScanning = false;
        }
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsConfirmOpen) && _vm.IsConfirmOpen)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => CancelConfirmButton.Focus()));
        }
        else if (e.PropertyName == nameof(MainViewModel.IsInfoOpen) && _vm.IsInfoOpen)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => InfoDoneButton.Focus()));
        }
        else if (e.PropertyName == nameof(MainViewModel.IsErrorOpen) && _vm.IsErrorOpen)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ErrorDoneButton.Focus()));
        }
    }

    // ---------------------------------------------------------------------
    // Window chrome
    // ---------------------------------------------------------------------

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ButtonBase>(e.OriginalSource as DependencyObject) != null)
            return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeRestore_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---------------------------------------------------------------------
    // Header / list interactions
    // ---------------------------------------------------------------------

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_isScanning || _vm.IsDeleting || _vm.IsLoading)
            return;
        await RescanAsync();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _vm.ClearSearch();
        if (_vm.ShowSearch)
            SearchBox.Focus();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsInteractionEnabled)
            return;
        _vm.ToggleSelectAllVisible();
    }

    private void WarningBanner_Click(object sender, MouseButtonEventArgs e)
    {
        if (_vm.IsInteractionEnabled)
            _vm.OpenInfo();
    }

    private void OpenInfo_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsLoading || _vm.IsDeleting || _isScanning)
            return;
        _vm.OpenInfo();
    }

    private void CloseInfo_Click(object sender, RoutedEventArgs e) => _vm.CloseInfo();
    private void CloseError_Click(object sender, RoutedEventArgs e) => _vm.CloseError();
    private void CancelConfirm_Click(object sender, RoutedEventArgs e) => _vm.CloseConfirm();

    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_suppressRowClickOnUp)
        {
            _suppressRowClickOnUp = false;
            e.Handled = true;
            return;
        }
        if (e.ChangedButton != MouseButton.Left)
            return;
        if (FindAncestor<ButtonBase>(e.OriginalSource as DependencyObject) != null)
            return;
        if (sender is FrameworkElement { DataContext: ModItemViewModel item })
        {
            item.IsSelected = !item.IsSelected;
            e.Handled = true;
        }
    }

    private void Row_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount < 2 || e.ChangedButton != MouseButton.Left)
            return;
        if (FindAncestor<ButtonBase>(e.OriginalSource as DependencyObject) != null)
            return;
        if (sender is FrameworkElement { DataContext: ModItemViewModel item })
        {
            // The first click's MouseUp already flipped the checkbox; undo that flip so a
            // double-click opens the folder without changing the selection.
            item.IsSelected = !item.IsSelected;
            _suppressRowClickOnUp = true;
            OpenFolder(item);
            e.Handled = true;
        }
    }

    private void OpenItemFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ModItemViewModel item })
            OpenFolder(item);
    }

    private void OpenFolder(ModItemViewModel item)
    {
        if (!_vm.IsInteractionEnabled)
            return;
        if (!ShellService.OpenFolder(item.FolderPath, out var error))
        {
            _settings.Log($"Open folder failed: {item.FolderPath}: {error}");
            ShowToast(error ?? "无法打开文件夹。", false);
        }
    }

    private void TrashItem_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsInteractionEnabled || sender is not FrameworkElement { DataContext: ModItemViewModel item })
            return;
        _vm.OpenConfirm(new[] { item });
    }

    private void TrashSelected_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsInteractionEnabled)
            return;
        var items = _vm.GetSelectedVisibleItems();
        if (items.Count == 0)
            return;
        _vm.OpenConfirm(items);
    }

    // ---------------------------------------------------------------------
    // Steam folder selection
    // ---------------------------------------------------------------------

    private async void ChooseSteamFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_isScanning || _vm.IsDeleting || _vm.IsLoading)
            return;

        var initial = _vm.InfoRootValue;
        if (string.IsNullOrWhiteSpace(initial) || !Directory.Exists(initial))
            initial = _savedRoot;

        var ownerHandle = new WindowInteropHelper(this).Handle;
        var selectedPath = FolderBrowser.PickFolder(ownerHandle, initial, "选择 Steam 安装目录或游戏库文件夹");
        if (string.IsNullOrWhiteSpace(selectedPath))
            return;

        var normalized = SteamDiscovery.NormalizeCandidateRoot(selectedPath);
        if (normalized == null)
        {
            ShowToast("没有在所选文件夹中找到 steamapps，请选择 Steam 安装目录或游戏库文件夹。", false);
            return;
        }

        _commandLineRoot = null;
        _savedRoot = normalized;
        _savedSettings.CustomSteamRoot = normalized;
        _settings.Save(_savedSettings);
        _settings.Log("Custom Steam root selected: " + normalized);

        if (await RescanAsync())
            ShowToast("已切换到自定义 Steam 目录并重新扫描。", true);
    }

    private async void RestoreAutoRoot_Click(object sender, RoutedEventArgs e)
    {
        if (_isScanning || _vm.IsDeleting || _vm.IsLoading)
            return;

        _commandLineRoot = null;
        _savedRoot = null;
        _savedSettings.CustomSteamRoot = null;
        _settings.Save(_savedSettings);
        _settings.Log("Restored automatic Steam detection.");

        if (await RescanAsync())
            ShowToast("已恢复自动检测。", true);
    }

    // ---------------------------------------------------------------------
    // Recycle Bin flow
    // ---------------------------------------------------------------------

    private async void ConfirmDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsDeleting)
            return;
        var pending = _vm.PendingItems.ToList();
        if (pending.Count == 0)
        {
            _vm.CloseConfirm();
            return;
        }

        _vm.CloseConfirm();
        await ExecuteDeleteAsync(pending);
    }

    private async Task ExecuteDeleteAsync(IReadOnlyList<ModItemViewModel> items)
    {
        if (items.Count == 0)
            return;

        _modelLookup.Clear();
        foreach (var item in items)
            _modelLookup[item.Model] = item;

        _vm.SetDeleting(true);
        _vm.UpdateDeleteProgress(0, items.Count, null);
        var hwnd = new WindowInteropHelper(this).Handle;
        var progress = new Progress<(int Index, int Total, OrphanMod? Item)>(report =>
        {
            if (!_vm.IsDeleting || report.Item == null)
                return;
            _modelLookup.TryGetValue(report.Item, out var vmItem);
            _vm.UpdateDeleteProgress(report.Index, report.Total, vmItem);
        });

        RecycleBatchResult batch;
        try
        {
            batch = await RecycleBinService.RecycleAsync(items.Select(i => i.Model).ToList(), hwnd, progress);
        }
        catch (Exception ex)
        {
            _settings.Log("Recycle operation failed: " + ex);
            _vm.SetDeleting(false);
            _vm.ShowError("无法移入回收站", "回收站操作没有完成，项目仍保留在列表中。", new[] { "• " + ex.Message });
            return;
        }

        _vm.SetDeleting(false);

        var successModels = batch.Results.Where(r => r.Success).Select(r => r.Item).ToHashSet();
        var succeeded = items.Where(i => successModels.Contains(i.Model)).ToList();
        var failed = batch.Results.Where(r => !r.Success).ToList();

        if (succeeded.Count > 0)
            _vm.RemoveItems(succeeded);

        if (failed.Count == 0)
        {
            var bytes = succeeded.Sum(i => i.Model.SizeBytes);
            ShowToast($"已将 {succeeded.Count} 项移入回收站  ·  释放 {SizeFormatter.FormatBytes(bytes)}", true);
            _settings.Log($"Recycled {succeeded.Count} item(s), {bytes} bytes.");
            return;
        }

        var details = failed
            .Select(r =>
            {
                _modelLookup.TryGetValue(r.Item, out var vmItem);
                var game = vmItem?.GameName ?? r.Item.GameName;
                return $"• {game} · {r.Item.ModId}：{r.Error ?? "未知错误"}";
            })
            .ToList();
        if (failed.Count > 1 && failed.Select(r => r.Error).Distinct().Count() == 1)
        {
            details = new List<string>
            {
                $"• {failed.Count} 个项目均未移动：{failed[0].Error ?? "未知错误"}"
            };
        }
        var title = succeeded.Count > 0 ? "部分项目未能移入回收站" : "未能移入回收站";
        var message = succeeded.Count > 0
            ? $"已成功移入回收站 {succeeded.Count} 项；另有 {failed.Count} 项处理失败，已保留在列表中。"
            : $"以下 {failed.Count} 项未能移入回收站，已保留在列表中。";
        _vm.ShowError(title, message, details);
        _settings.Log($"Recycle result: success={succeeded.Count}, failed={failed.Count}; " + string.Join(" | ", failed.Select(r => $"{r.Item.FolderPath}: {r.Error}")));
    }

    // ---------------------------------------------------------------------
    // Overlay backdrop / keyboard
    // ---------------------------------------------------------------------

    private void OverlayCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void ConfirmBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _vm.CloseConfirm();
        e.Handled = true;
    }

    private void InfoBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _vm.CloseInfo();
        e.Handled = true;
    }

    private void ErrorBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _vm.CloseError();
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            if (_vm.IsErrorOpen) { _vm.CloseError(); e.Handled = true; }
            else if (_vm.IsInfoOpen) { _vm.CloseInfo(); e.Handled = true; }
            else if (_vm.IsConfirmOpen) { _vm.CloseConfirm(); e.Handled = true; }
            else if (SearchBox.IsKeyboardFocusWithin && _vm.HasSearchText) { _vm.ClearSearch(); e.Handled = true; }
            return;
        }

        if (e.Key == Key.F5)
        {
            if (!_vm.IsLoading && !_vm.IsDeleting && !_vm.IsConfirmOpen && !_vm.IsInfoOpen && !_vm.IsErrorOpen && !_isScanning)
            {
                _ = RescanAsync();
                e.Handled = true;
            }
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            if (_vm.ShowSearch && !_vm.IsConfirmOpen && !_vm.IsInfoOpen && !_vm.IsErrorOpen)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
        {
            if (!SearchBox.IsKeyboardFocusWithin && _vm.IsInteractionEnabled
                && !_vm.IsConfirmOpen && !_vm.IsInfoOpen && !_vm.IsErrorOpen
                && _vm.ShowListPanel && !_vm.AllVisibleSelected)
            {
                _vm.ToggleSelectAllVisible();
                e.Handled = true;
            }
        }
    }

    // ---------------------------------------------------------------------
    // Toast
    // ---------------------------------------------------------------------

    private void ShowToast(string message, bool success)
    {
        if (_isClosing)
            return;

        _toastVersion++;
        _toastTimer.Stop();
        ToastText.Text = message;
        ToastBorder.Background = (Brush)FindResource(success ? "Brush.ToastSuccess" : "Brush.ToastError");
        ToastIconBg.Background = (Brush)FindResource(success ? "Brush.ToastSuccessIcon" : "Brush.ToastErrorIcon");
        ToastIcon.Text = success ? "\uE73E" : "\uE783";

        ToastHost.Visibility = Visibility.Visible;
        ToastHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        ToastTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });

        _toastTimer.Interval = TimeSpan.FromMilliseconds(success ? 4200 : 5600);
        _toastTimer.Start();
    }

    private void ToastTimer_Tick(object? sender, EventArgs e) => HideToast();

    private void HideToast()
    {
        _toastTimer.Stop();
        var version = ++_toastVersion;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) =>
        {
            if (version == _toastVersion && !_isClosing)
                ToastHost.Visibility = Visibility.Collapsed;
        };
        ToastHost.BeginAnimation(OpacityProperty, fade);
        ToastTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 8, TimeSpan.FromMilliseconds(160)));
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var current = source;
        while (current != null)
        {
            if (current is T match)
                return match;
            current = GetParent(current);
        }
        return null;
    }

    private static DependencyObject? GetParent(DependencyObject current)
    {
        if (current is Visual or System.Windows.Media.Media3D.Visual3D)
            return VisualTreeHelper.GetParent(current);
        if (current is ContentElement content)
            return ContentOperations.GetParent(content) ?? (content as FrameworkContentElement)?.Parent;
        return LogicalTreeHelper.GetParent(current);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
