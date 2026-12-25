using System.Windows.Media;
using System.IO;
using WorkshopSweeper.Core.Models;
using WorkshopSweeper.Core.Services;

namespace WorkshopSweeper.App.ViewModels;

public sealed class ModItemViewModel : ObservableObject
{
    private readonly Action<ModItemViewModel> _selectionChanged;
    private bool _isSelected;

    public ModItemViewModel(OrphanMod model, Action<ModItemViewModel> selectionChanged)
    {
        Model = model;
        _selectionChanged = selectionChanged;
        SearchBlob = string.Join("\n", model.DisplayTitle, model.GameName, model.ModId, model.AppId, model.FolderPath);
        RelativePath = BuildRelativePath(model);
    }

    public OrphanMod Model { get; }
    public string SearchBlob { get; }

    public string AppId => Model.AppId;
    public string ModId => Model.ModId;
    public string GameName => Model.GameName;
    public string Title => Model.DisplayTitle;
    public string FolderPath => Model.FolderPath;
    public string Path => Model.FolderPath;
    public string RelativePath { get; }
    public string LibrarySummary => $"库 · {Model.LibraryPath}";
    public string SizeText => SizeFormatter.FormatBytes(Model.SizeBytes);

    public string Subtitle => Model.HasLocalTitle
        ? $"{Model.GameName}  ·  ID {Model.ModId}"
        : Model.GameName;

    public string SizeTooltip => Model.FileCount == 0
        ? "空文件夹"
        : $"{SizeFormatter.FormatCount(Model.FileCount)} 个文件";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
                _selectionChanged(this);
        }
    }

    private static string BuildRelativePath(OrphanMod model)
    {
        try
        {
            var relative = System.IO.Path.GetRelativePath(model.LibraryPath, model.FolderPath);
            return relative.StartsWith("..", StringComparison.Ordinal) ? model.FolderPath : relative;
        }
        catch
        {
            return model.FolderPath;
        }
    }
}

public sealed class GameFilterItem
{
    public GameFilterItem(string? appId, string label, int count, Brush dotBrush)
    {
        AppId = appId;
        Label = label;
        Count = count;
        DotBrush = dotBrush;
    }

    public string? AppId { get; }
    public string Label { get; }
    public int Count { get; }
    public Brush DotBrush { get; }
    public bool IsAll => AppId == null;
    public string CountText => Count.ToString();
    public string AutomationName => $"{Label}，{Count} 项";
}

public sealed class ConfirmGroupLine
{
    public ConfirmGroupLine(string label, string summary)
    {
        Label = label;
        Summary = summary;
    }

    public string Label { get; }
    public string Summary { get; }
}
