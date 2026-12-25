using System.Collections.ObjectModel;
using System.Windows.Media;
using WorkshopSweeper.Core.Models;
using WorkshopSweeper.Core.Services;

namespace WorkshopSweeper.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private static readonly Color[] GameDotColors =
    {
        Color.FromRgb(0x8D, 0xE6, 0xC2),
        Color.FromRgb(0x8C, 0xCD, 0xF0),
        Color.FromRgb(0xF2, 0xC7, 0x7B),
        Color.FromRgb(0xF0, 0x9C, 0x8D),
        Color.FromRgb(0xBB, 0xAD, 0xF4),
        Color.FromRgb(0xBB, 0xDA, 0x8C)
    };

    private readonly Brush _allDotBrush;
    private readonly Dictionary<string, Brush> _dotBrushes = new(StringComparer.Ordinal);

    private List<ModItemViewModel> _all = new();
    private List<ModItemViewModel> _visible = new();
    private ScanResult? _result;
    private SteamEnvironment? _environment;
    private GameFilterItem? _selectedFilter;
    private bool _suppressFilter;
    private bool _suppressSelection;
    private string _searchText = "";
    private bool _isLoading = true;
    private string _loadingMessage = "正在准备扫描…";
    private bool _hasSteam;
    private bool _hasScanned;
    private bool _hasWorkshopContent;
    private bool _isDeleting;
    private string _deleteProgressText = "";
    private string _deleteProgressDetail = "";
    private bool _isConfirmOpen;
    private bool _isInfoOpen;
    private bool _isErrorOpen;
    private string _errorTitle = "";
    private string _errorMessage = "";
    private bool _hasErrorDetails;
    private string _noSteamTitle = "没有找到 Steam";
    private string _noSteamSubtitle = "请确认已安装 Steam，或手动选择包含 steamapps 的 Steam 安装目录 / 游戏库文件夹。";
    private string _headerSubtitle = "";
    private string _emptyTitle = "工坊很干净";
    private string _emptySubtitle = "";
    private string _warningBannerText = "";
    private string _warningsText = "";
    private string _scanInfoText = "";
    private string _infoRootTitle = "Steam 目录";
    private string _infoRootValue = "尚未检测";
    private string _infoLibraryText = "";
    private bool _showRestoreAutoButton;
    private string _confirmLeadText = "";
    private string _confirmCountText = "";
    private string _confirmButtonText = "移入回收站";
    private IReadOnlyList<ModItemViewModel> _pendingItems = Array.Empty<ModItemViewModel>();
    private int _visibleSelectedCount;
    private long _visibleSelectedBytes;
    private long _totalBytes;
    private int _totalGames;
    private List<string> _warnings = new();

    public MainViewModel()
    {
        _allDotBrush = Freeze(Color.FromRgb(0x8D, 0xE6, 0xC2));
        var all = new GameFilterItem(null, "全部残留", 0, _allDotBrush);
        GameFilters.Add(all);
        _selectedFilter = all;
        ConfirmGroups = new ObservableCollection<ConfirmGroupLine>();
        ErrorDetails = new ObservableCollection<string>();
    }

    public ObservableCollection<GameFilterItem> GameFilters { get; } = new();
    public ObservableCollection<ConfirmGroupLine> ConfirmGroups { get; }
    public ObservableCollection<string> ErrorDetails { get; }

    public IReadOnlyList<ModItemViewModel> VisibleItems => _visible;

    public GameFilterItem? SelectedGameFilter
    {
        get => _selectedFilter;
        set
        {
            if (_suppressFilter || value == null || ReferenceEquals(value, _selectedFilter))
                return;
            _selectedFilter = value;
            OnPropertyChanged();
            ApplyFilter();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value ?? string.Empty))
                return;
            OnPropertyChanged(nameof(HasSearchText));
            ApplyFilter();
        }
    }

    public bool HasSearchText => !string.IsNullOrEmpty(_searchText);

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
                RaiseStateProperties();
        }
    }

    public string LoadingMessage
    {
        get => _loadingMessage;
        private set => SetProperty(ref _loadingMessage, value);
    }

    public bool HasSteam
    {
        get => _hasSteam;
        private set => SetProperty(ref _hasSteam, value);
    }

    public bool HasScanned
    {
        get => _hasScanned;
        private set => SetProperty(ref _hasScanned, value);
    }

    public bool HasWarnings => _warnings.Count > 0;
    public string WarningBannerText => _warningBannerText;
    public string WarningsText => _warningsText;
    public bool ShowWarningBanner => HasWarnings && HasScanned && !IsLoading;
    public bool ShowRestoreAutoButton => _showRestoreAutoButton;
    public string ScanInfoText => _scanInfoText;
    public string InfoRootTitle => _infoRootTitle;
    public string InfoRootValue => _infoRootValue;
    public string InfoLibraryText => _infoLibraryText;

    public bool ShowLoadingPanel => IsLoading;
    public bool ShowNoSteamPanel => !IsLoading && HasScanned && !HasSteam;
    public bool ShowEmptyPanel => !IsLoading && HasScanned && HasSteam && _all.Count == 0;
    public bool ShowNoResultsPanel => !IsLoading && HasScanned && HasSteam && _all.Count > 0 && _visible.Count == 0;
    public bool ShowListPanel => !IsLoading && HasScanned && HasSteam && _visible.Count > 0;
    public bool ShowStats => !IsLoading && HasScanned && HasSteam && _all.Count > 0;
    public bool ShowSearch => !IsLoading && HasScanned && HasSteam && _all.Count > 0;

    public string HeaderSubtitle => _headerSubtitle;
    public string EmptyTitle => _emptyTitle;
    public string EmptySubtitle => _emptySubtitle;
    public string NoSteamTitle => _noSteamTitle;
    public string NoSteamSubtitle => _noSteamSubtitle;

    public string TotalCountText => SizeFormatter.FormatCount(_all.Count);
    public string TotalSizeText => SizeFormatter.FormatBytes(_totalBytes);
    public string TotalGameCountText => SizeFormatter.FormatCount(_totalGames);

    public int VisibleSelectedCount => _visibleSelectedCount;
    public bool HasSelection => _visibleSelectedCount > 0;
    public bool AllVisibleSelected => _visible.Count > 0 && _visibleSelectedCount == _visible.Count;
    public bool PartiallySelected => _visibleSelectedCount > 0 && _visibleSelectedCount < _visible.Count;
    public string SelectionState => AllVisibleSelected ? "All" : PartiallySelected ? "Some" : "None";
    public string SelectionSummaryText => _visibleSelectedCount > 0
        ? $"已选 {SizeFormatter.FormatCount(_visibleSelectedCount)} 项  ·  合计 {SizeFormatter.FormatBytes(_visibleSelectedBytes)}"
        : "未选择项目";
    public string TrashButtonText => _visibleSelectedCount > 0
        ? $"移入回收站 ({_visibleSelectedCount})"
        : "移入回收站";

    public bool IsConfirmOpen
    {
        get => _isConfirmOpen;
        private set => SetProperty(ref _isConfirmOpen, value);
    }

    public string ConfirmLeadText => _confirmLeadText;
    public string ConfirmCountText => _confirmCountText;
    public string ConfirmButtonText => _confirmButtonText;
    public IReadOnlyList<ModItemViewModel> PendingItems => _pendingItems;

    public bool IsInfoOpen
    {
        get => _isInfoOpen;
        private set => SetProperty(ref _isInfoOpen, value);
    }

    public bool IsErrorOpen
    {
        get => _isErrorOpen;
        private set => SetProperty(ref _isErrorOpen, value);
    }

    public string ErrorTitle => _errorTitle;
    public string ErrorMessage => _errorMessage;
    public bool HasErrorDetails => _hasErrorDetails;

    public bool IsDeleting
    {
        get => _isDeleting;
        private set
        {
            if (SetProperty(ref _isDeleting, value))
                OnPropertyChanged(nameof(IsInteractionEnabled));
        }
    }

    public bool IsInteractionEnabled => !IsLoading && !IsDeleting;
    public string DeleteProgressText => _deleteProgressText;
    public string DeleteProgressDetail => _deleteProgressDetail;

    public void StartLoading(string message)
    {
        _isConfirmOpen = false;
        _isInfoOpen = false;
        _isErrorOpen = false;
        OnPropertyChanged(nameof(IsConfirmOpen));
        OnPropertyChanged(nameof(IsInfoOpen));
        OnPropertyChanged(nameof(IsErrorOpen));
        _loadingMessage = message;
        _isLoading = true;
        HasScanned = false;
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(LoadingMessage));
        OnPropertyChanged(nameof(IsInteractionEnabled));
        UpdateDerivedTexts();
        RaiseStateProperties();
    }

    public void UpdateLoadingMessage(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            LoadingMessage = message;
    }

    public void ApplyScan(SteamEnvironment environment, ScanResult result)
    {
        _suppressSelection = true;
        _environment = environment;
        _result = result;
        _warnings = result.Warnings.ToList();
        _hasWorkshopContent = result.HasWorkshopContent;
        _noSteamTitle = environment.IsCustomRoot && !environment.FoundSteam ? "Steam 目录不可用" : "没有找到 Steam";
        _noSteamSubtitle = environment.IsCustomRoot && !environment.FoundSteam
            ? "当前自定义的 Steam 目录不可用，请重新选择包含 steamapps 的文件夹，或恢复自动检测。"
            : "请确认已安装 Steam，或手动选择包含 steamapps 的 Steam 安装目录 / 游戏库文件夹。";
        _all = result.Items.Select(m => new ModItemViewModel(m, OnItemSelectionChanged)).ToList();
        _dotBrushes.Clear();
        foreach (var item in _all)
            item.IsSelected = true;

        _isLoading = false;
        _hasScanned = true;
        _hasSteam = environment.FoundSteam;
        RecomputeTotals();
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(HasScanned));
        OnPropertyChanged(nameof(HasSteam));
        OnPropertyChanged(nameof(IsInteractionEnabled));

        var preferredAppId = _selectedFilter?.AppId;
        _suppressSelection = false;
        RebuildFilters(preferredAppId);
        UpdateInfoProperties(environment, result);
        UpdateDerivedTexts();
        RaiseStateProperties();
    }

    public void ApplyScanFailure(string message, SteamEnvironment? environment = null, IEnumerable<string>? warnings = null)
    {
        _suppressSelection = true;
        _suppressFilter = true;
        _all = new List<ModItemViewModel>();
        _visible = new List<ModItemViewModel>();
        _environment = environment;
        _result = null;
        _warnings = warnings?.ToList() ?? new List<string>();
        if (!_warnings.Contains(message))
            _warnings.Add(message);
        _hasWorkshopContent = false;
        _noSteamTitle = "扫描时遇到问题";
        _noSteamSubtitle = message + " 请检查 Steam 目录，或稍后重试。";
        _isLoading = false;
        _hasScanned = true;
        _hasSteam = false;
        _selectedFilter = null;
        GameFilters.Clear();
        var all = new GameFilterItem(null, "全部残留", 0, _allDotBrush);
        GameFilters.Add(all);
        _selectedFilter = all;
        OnPropertyChanged(nameof(SelectedGameFilter));
        _suppressFilter = false;
        _suppressSelection = false;
        _searchText = "";
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(HasSearchText));
        RecomputeTotals();
        _visible = new List<ModItemViewModel>();
        OnPropertyChanged(nameof(VisibleItems));
        _visibleSelectedCount = 0;
        _visibleSelectedBytes = 0;
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(HasScanned));
        OnPropertyChanged(nameof(HasSteam));
        OnPropertyChanged(nameof(IsInteractionEnabled));
        UpdateInfoProperties(environment, null);
        UpdateWarningProperties();
        UpdateDerivedTexts();
        OnPropertyChanged(nameof(WarningsText));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(ShowWarningBanner));
        OnPropertyChanged(nameof(WarningBannerText));
        OnPropertyChanged(nameof(ScanInfoText));
        OnPropertyChanged(nameof(ShowRestoreAutoButton));
        RaiseSelectionProperties();
        RaiseStateProperties();
    }

    public void ClearSearch() => SearchText = string.Empty;

    public IReadOnlyList<ModItemViewModel> GetSelectedVisibleItems()
        => _visible.Where(i => i.IsSelected).ToList();

    public void ToggleSelectAllVisible()
    {
        if (_visible.Count == 0)
            return;
        var select = _visibleSelectedCount < _visible.Count;
        _suppressSelection = true;
        foreach (var item in _visible)
            item.IsSelected = select;
        _suppressSelection = false;
        RefreshSelection();
    }

    public void OpenConfirm(IReadOnlyList<ModItemViewModel> items)
    {
        var selected = items.Where(i => _all.Contains(i)).ToList();
        if (selected.Count == 0)
            return;

        _pendingItems = selected;
        var totalBytes = selected.Sum(i => i.Model.SizeBytes);
        _confirmLeadText = selected.Count == 1
            ? "以下残留项目将被移入 Windows 回收站："
            : $"以下 {selected.Count} 个残留项目将被移入 Windows 回收站：";
        _confirmCountText = $"已选择 {selected.Count} 项，合计 {SizeFormatter.FormatBytes(totalBytes)}。";
        _confirmButtonText = $"移入回收站 ({selected.Count})";
        OnPropertyChanged(nameof(ConfirmLeadText));
        OnPropertyChanged(nameof(ConfirmCountText));
        OnPropertyChanged(nameof(ConfirmButtonText));

        ConfirmGroups.Clear();
        var groups = selected
            .GroupBy(i => new { i.AppId, i.GameName })
            .Select(g => new { g.Key.GameName, Count = g.Count(), Bytes = g.Sum(i => i.Model.SizeBytes) })
            .OrderByDescending(g => g.Bytes)
            .ThenBy(g => g.GameName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var group in groups.Take(5))
            ConfirmGroups.Add(new ConfirmGroupLine(group.GameName, $"{group.Count} 项  ·  {SizeFormatter.FormatBytes(group.Bytes)}"));
        if (groups.Count > 5)
            ConfirmGroups.Add(new ConfirmGroupLine("…", $"以及另外 {groups.Count - 5} 款游戏"));

        IsConfirmOpen = true;
    }

    public void CloseConfirm()
    {
        IsConfirmOpen = false;
        _pendingItems = Array.Empty<ModItemViewModel>();
    }

    public void OpenInfo() => IsInfoOpen = true;
    public void CloseInfo() => IsInfoOpen = false;

    public void ShowError(string title, string message, IEnumerable<string>? details = null)
    {
        _errorTitle = title;
        _errorMessage = message;
        ErrorDetails.Clear();
        if (details != null)
        {
            foreach (var detail in details)
                ErrorDetails.Add(detail);
        }
        _hasErrorDetails = ErrorDetails.Count > 0;
        OnPropertyChanged(nameof(ErrorTitle));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasErrorDetails));
        IsErrorOpen = true;
    }

    public void CloseError() => IsErrorOpen = false;

    public void SetDeleting(bool deleting)
    {
        IsDeleting = deleting;
        if (!deleting)
        {
            _deleteProgressText = "";
            _deleteProgressDetail = "";
            OnPropertyChanged(nameof(DeleteProgressText));
            OnPropertyChanged(nameof(DeleteProgressDetail));
        }
    }

    public void UpdateDeleteProgress(int index, int total, ModItemViewModel? item)
    {
        _deleteProgressText = $"正在移入回收站…  {index} / {total}";
        _deleteProgressDetail = item == null ? "" : $"{item.GameName}  ·  {item.ModId}";
        OnPropertyChanged(nameof(DeleteProgressText));
        OnPropertyChanged(nameof(DeleteProgressDetail));
    }

    public void RemoveItems(IEnumerable<ModItemViewModel> removedItems)
    {
        var removeSet = removedItems.ToHashSet();
        if (removeSet.Count == 0)
            return;

        var oldAppId = _selectedFilter?.AppId;
        _all.RemoveAll(removeSet.Contains);
        if (_all.Count == 0 && _searchText.Length > 0)
        {
            _searchText = "";
            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(HasSearchText));
        }
        RecomputeTotals();
        RebuildFilters(oldAppId);
    }

    private void OnItemSelectionChanged(ModItemViewModel item)
    {
        if (_suppressSelection)
            return;
        RefreshSelection();
    }

    private void RebuildFilters(string? preferredAppId)
    {
        var wasSuppressed = _suppressFilter;
        _suppressFilter = true;
        try
        {
            var groups = _all
                .GroupBy(i => new { i.AppId, i.GameName })
                .Select(g => new { g.Key.AppId, g.Key.GameName, Count = g.Count() })
                .OrderByDescending(g => g.Count)
                .ThenBy(g => g.GameName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var rebuilt = new List<GameFilterItem>
            {
                new(null, "全部残留", _all.Count, _allDotBrush)
            };

            foreach (var group in groups)
            {
                if (!_dotBrushes.TryGetValue(group.AppId, out var brush))
                {
                    brush = Freeze(GameDotColors[_dotBrushes.Count % GameDotColors.Length]);
                    _dotBrushes[group.AppId] = brush;
                }
                rebuilt.Add(new GameFilterItem(group.AppId, group.GameName, group.Count, brush));
            }

            GameFilters.Clear();
            foreach (var item in rebuilt)
                GameFilters.Add(item);

            _selectedFilter = preferredAppId == null
                ? rebuilt[0]
                : rebuilt.FirstOrDefault(f => f.AppId == preferredAppId) ?? rebuilt[0];
            OnPropertyChanged(nameof(SelectedGameFilter));
        }
        finally
        {
            _suppressFilter = wasSuppressed;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (_suppressFilter)
            return;

        IEnumerable<ModItemViewModel> query = _all;
        var filter = _selectedFilter;
        if (filter is { IsAll: false })
            query = query.Where(i => i.AppId == filter.AppId);

        var search = _searchText.Trim();
        if (search.Length > 0)
        {
            query = query.Where(i => i.SearchBlob.Contains(search, StringComparison.OrdinalIgnoreCase)
                                     || i.DisplaySearchSize().Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        _visible = query.ToList();
        OnPropertyChanged(nameof(VisibleItems));
        RefreshSelection();
        UpdateDerivedTexts();
        RaiseStateProperties();
    }

    private void RefreshSelection()
    {
        _visibleSelectedCount = _visible.Count(i => i.IsSelected);
        _visibleSelectedBytes = _visible.Where(i => i.IsSelected).Sum(i => i.Model.SizeBytes);
        RaiseSelectionProperties();
    }

    private void RaiseSelectionProperties()
    {
        OnPropertyChanged(nameof(VisibleSelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(AllVisibleSelected));
        OnPropertyChanged(nameof(PartiallySelected));
        OnPropertyChanged(nameof(SelectionState));
        OnPropertyChanged(nameof(SelectionSummaryText));
        OnPropertyChanged(nameof(TrashButtonText));
    }

    private void RecomputeTotals()
    {
        _totalBytes = _all.Sum(i => i.Model.SizeBytes);
        _totalGames = _all.Select(i => i.AppId).Distinct(StringComparer.Ordinal).Count();
        OnPropertyChanged(nameof(TotalCountText));
        OnPropertyChanged(nameof(TotalSizeText));
        OnPropertyChanged(nameof(TotalGameCountText));
    }

    private void UpdateDerivedTexts()
    {
        var visibleCount = _visible.Count;
        var visibleBytes = _visible.Sum(i => i.Model.SizeBytes);

        if (_isLoading)
        {
            _headerSubtitle = "正在扫描本机工坊与订阅记录…";
        }
        else if (!_hasScanned)
        {
            _headerSubtitle = "";
        }
        else if (!_hasSteam)
        {
            _headerSubtitle = _noSteamTitle == "没有找到 Steam"
                ? "没有找到 Steam，请手动选择安装目录。"
                : "当前 Steam 目录不可用，请重新选择或恢复自动检测。";
        }
        else if (_all.Count == 0)
        {
            _headerSubtitle = HasWarnings
                ? "未发现可确认的残留项目；有部分记录未能读取。"
                : "所有工坊目录都在订阅记录中，没有发现残留。";
        }
        else if (HasSearchText)
        {
            _headerSubtitle = visibleCount == 0
                ? "没有找到匹配的未订阅项目。"
                : $"找到 {visibleCount} 个匹配项，共占用 {SizeFormatter.FormatBytes(visibleBytes)}。";
        }
        else if (_selectedFilter is { IsAll: false })
        {
            _headerSubtitle = $"{_selectedFilter.Label} 中有 {visibleCount} 个未订阅项目，共占用 {SizeFormatter.FormatBytes(visibleBytes)}。";
        }
        else
        {
            _headerSubtitle = $"发现 {_all.Count} 个未订阅的工坊残留，共占用 {SizeFormatter.FormatBytes(_totalBytes)}。";
        }

        if (_all.Count == 0)
        {
            if (_hasWorkshopContent)
            {
                _emptyTitle = "工坊很干净";
                _emptySubtitle = HasWarnings
                    ? "没有找到可确认的残留项目。请查看扫描提示，确认是否有记录未能读取。"
                    : "所有工坊目录都在订阅记录中，没有发现未订阅的残留。";
            }
            else
            {
                _emptyTitle = "暂未发现工坊内容";
                _emptySubtitle = HasWarnings
                    ? "扫描未能完整读取工坊内容，请查看检测说明。"
                    : "已扫描本机 Steam 库，但其中还没有创意工坊内容。";
            }
        }
    }

    private void RaiseStateProperties()
    {
        OnPropertyChanged(nameof(ShowLoadingPanel));
        OnPropertyChanged(nameof(ShowNoSteamPanel));
        OnPropertyChanged(nameof(ShowEmptyPanel));
        OnPropertyChanged(nameof(ShowNoResultsPanel));
        OnPropertyChanged(nameof(ShowListPanel));
        OnPropertyChanged(nameof(ShowStats));
        OnPropertyChanged(nameof(ShowSearch));
        OnPropertyChanged(nameof(ShowWarningBanner));
        OnPropertyChanged(nameof(HeaderSubtitle));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptySubtitle));
        OnPropertyChanged(nameof(NoSteamTitle));
        OnPropertyChanged(nameof(NoSteamSubtitle));
        OnPropertyChanged(nameof(TotalCountText));
        OnPropertyChanged(nameof(TotalSizeText));
        OnPropertyChanged(nameof(TotalGameCountText));
        OnPropertyChanged(nameof(IsInteractionEnabled));
        OnPropertyChanged(nameof(WarningBannerText));
        OnPropertyChanged(nameof(WarningsText));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(ScanInfoText));
        OnPropertyChanged(nameof(InfoRootTitle));
        OnPropertyChanged(nameof(InfoRootValue));
        OnPropertyChanged(nameof(InfoLibraryText));
        OnPropertyChanged(nameof(ShowRestoreAutoButton));
    }

    private void UpdateInfoProperties(SteamEnvironment? environment, ScanResult? result)
    {
        _showRestoreAutoButton = environment?.IsCustomRoot == true;
        if (environment == null)
        {
            _infoRootTitle = "Steam 目录";
            _infoRootValue = "尚未检测";
            _infoLibraryText = "";
            _scanInfoText = "尚未完成扫描。";
        }
        else if (!environment.FoundSteam)
        {
            _infoRootTitle = environment.IsCustomRoot ? "自定义 Steam 目录" : "Steam 目录";
            _infoRootValue = environment.IsCustomRoot
                ? environment.CustomRoot ?? environment.PrimaryRoot ?? "无效目录"
                : "未自动检测到 Steam";
            _infoLibraryText = environment.IsCustomRoot ? "未找到可用的 steamapps 文件夹" : "未扫描任何 Steam 库。";
            _scanInfoText = environment.IsCustomRoot
                ? "指定的目录无效或不存在，因此没有扫描工坊内容。"
                : "未找到 Steam 安装目录，因此没有扫描工坊内容。";
        }
        else
        {
            _infoRootTitle = environment.IsCustomRoot ? "自定义 Steam 目录" : "自动检测的 Steam 目录";
            _infoRootValue = environment.PrimaryRoot ?? "未知";
            _infoLibraryText = $"已发现 {environment.Libraries.Count} 个 Steam 库文件夹";
            if (result == null)
            {
                _scanInfoText = "扫描尚未完成。";
            }
            else
            {
                var lines = new List<string>
                {
                    $"已扫描 {result.LibrariesScanned} 个 Steam 库，检查了 {result.AppsScanned} 个工坊应用、{SizeFormatter.FormatCount(result.ContentFoldersChecked)} 个 Mod 文件夹。",
                    $"已读取 {result.SubscriptionCachesRead} 个订阅缓存与 {result.ManifestsRead} 份工坊清单。"
                };
                if (result.FallbackAppsCount > 0)
                    lines.Add($"{result.FallbackAppsCount} 个应用没有订阅缓存，已回退使用工坊清单判断。");
                if (result.IgnoredSystemApps > 0)
                    lines.Add($"已自动忽略 {result.IgnoredSystemApps} 个系统配置应用（Steam 输入配置）。");
                if (result.ContentAppsCount > 0)
                    lines.Add($"其中 {result.ContentAppsCount} 个游戏有本地工坊内容，本次扫描共发现 {result.Items.Count} 个未订阅残留。");
                _scanInfoText = string.Join(Environment.NewLine, lines);
            }
        }

        UpdateWarningProperties();
    }

    private void UpdateWarningProperties()
    {
        if (_warnings.Count == 0)
        {
            _warningsText = "";
            _warningBannerText = "";
            return;
        }

        _warningsText = "• " + string.Join($"{Environment.NewLine}• ", _warnings);
        _warningBannerText = $"有 {_warnings.Count} 条扫描提示，部分结果可能不完整  ·  查看检测说明";
    }

    private static Brush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

internal static class ModItemSearchExtensions
{
    public static string DisplaySearchSize(this ModItemViewModel item) => item.SizeText;
}
