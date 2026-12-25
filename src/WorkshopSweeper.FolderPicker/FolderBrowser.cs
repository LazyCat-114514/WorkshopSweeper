using System.IO;
using System.Windows.Forms;

namespace WorkshopSweeper.FolderPicker;

/// <summary>
/// Small WinForms-backed folder picker, kept in its own assembly so the WPF project does not
/// mix WinForms and WPF namespaces. Uses the classic FolderBrowserDialog, which is available
/// on every supported Windows version and in the self-contained .NET 7 runtime.
/// </summary>
public static class FolderBrowser
{
    public static string? PickFolder(IntPtr ownerHandle, string? initialDirectory, string title)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = title,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            dialog.SelectedPath = initialDirectory;

        var owner = ownerHandle != IntPtr.Zero ? new WindowHandleOwner(ownerHandle) : null;
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    private sealed class WindowHandleOwner : IWin32Window
    {
        public WindowHandleOwner(IntPtr handle) => Handle = handle;
        public IntPtr Handle { get; }
    }
}
