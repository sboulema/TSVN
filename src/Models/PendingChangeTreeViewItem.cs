using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.UI;
using System.Runtime.Serialization;
using TSVN.Helpers;

namespace TSVN.Models;

/// <summary>
/// A node in the Pending Changes tree: the repository root, a folder or a changed file.
/// Exposes the data and commands that the tool window binds to.
/// </summary>
[DataContract]
public class PendingChangeTreeViewItem : NotifyPropertyChangedObject
{
    private string _label = string.Empty;
    private List<PendingChangeTreeViewItem> _children = [];
    private ImageMoniker _moniker;
    private char _changeType;
    private bool _isSelected;
    private bool _isExpanded = true;

    private readonly VisualStudioExtensibility _extensibility;
    private readonly CommandHelper _commandHelper;

    /// <summary>
    /// Creates a new tree item and wires up its commands.
    /// </summary>
    /// <param name="extensibility">The extensibility object, used to open documents in Visual Studio.</param>
    /// <param name="commandHelper">Helper used to run TortoiseSVN commands.</param>
    public PendingChangeTreeViewItem(
        VisualStudioExtensibility extensibility, CommandHelper commandHelper)
    {
        _extensibility = extensibility;
        _commandHelper = commandHelper;

        OpenCommand = new AsyncCommand(OpenFile);
        UndoCommand = new AsyncCommand(Undo);
        HistoryCommand = new AsyncCommand(History);
        DiffCommand = new AsyncCommand(Diff);
        BlameCommand = new AsyncCommand(Blame);

        ToggleExpandedCommand = new AsyncCommand(ToggleExpanded);
        DoubleClickCommand = new AsyncCommand(DoubleClick);
    }

    /// <summary>
    /// Whether this node is expanded. Bound two-way to the tree view item.
    /// </summary>
    [DataMember]
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>
    /// Expands or collapses this node.
    /// </summary>
    [DataMember]
    public IAsyncCommand ToggleExpandedCommand { get; }

    /// <summary>
    /// Expands or collapses a folder, or opens the diff for a file.
    /// </summary>
    [DataMember]
    public IAsyncCommand DoubleClickCommand { get; }

    private Task ToggleExpanded(object? commandParameter, CancellationToken cancellationToken)
    {
        IsExpanded = !IsExpanded;

        return Task.CompletedTask;
    }

    private async Task DoubleClick(object? commandParameter, CancellationToken cancellationToken)
    {
        if (HasChildren)
        {
            IsExpanded = !IsExpanded;

            return;
        }

        await Diff(commandParameter, cancellationToken);
    }

    /// <summary>
    /// The text shown for this node: the folder or file name, or the repository root path for the root.
    /// </summary>
    [DataMember]
    public string Label
    {
        get => _label;
        set => SetProperty(ref _label, value);
    }

    /// <summary>
    /// The Subversion status character of the change (for example <c>M</c>, <c>A</c>, <c>D</c> or <c>?</c>).
    /// Only set on files; folder nodes keep the default value.
    /// </summary>
    /// <remarks>
    /// Changing the value also raises change notifications for the <c>Can*</c> properties that depend on it.
    /// </remarks>
    [DataMember]
    public char ChangeType
    {
        get => _changeType;
        set
        {
            if (SetProperty(ref _changeType, value))
            {
                RaiseNotifyPropertyChangedEvent(nameof(CanOpen));
                RaiseNotifyPropertyChangedEvent(nameof(CanBlame));
                RaiseNotifyPropertyChangedEvent(nameof(CanUndo));
            }
        }
    }

    /// <summary>
    /// The child nodes of this node. Empty for files.
    /// </summary>
    /// <remarks>
    /// Setting a new list also raises change notifications for <see cref="HasChildren"/>
    /// and the <c>Can*</c> properties that depend on it.
    /// Adding to the existing list in place does not notify the UI,
    /// so build the full tree before handing it to the tool window.
    /// </remarks>
    [DataMember]
    public List<PendingChangeTreeViewItem> Children
    {
        get => _children;
        set
        {
            if (SetProperty(ref _children, value))
            {
                RaiseNotifyPropertyChangedEvent(nameof(HasChildren));
                RaiseNotifyPropertyChangedEvent(nameof(CanOpen));
                RaiseNotifyPropertyChangedEvent(nameof(CanDiff));
                RaiseNotifyPropertyChangedEvent(nameof(CanBlame));
            }
        }
    }

    /// <summary>
    /// Whether this node is currently selected in the tree. Bound two-way to the tree view item.
    /// </summary>
    [DataMember]
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// The icon shown next to the label.
    /// </summary>
    [DataMember]
    public ImageMoniker Moniker
    {
        get => _moniker;
        set => SetProperty(ref _moniker, value);
    }

    /// <summary>
    /// The nesting level of this node in the tree. The root is level 0.
    /// Set before the item is bound; it does not raise change notifications.
    /// </summary>
    internal int Depth { get; set; }

    /// <summary>
    /// The horizontal space in device-independent pixels that the row content is indented by,
    /// derived from <see cref="Depth"/>.
    /// </summary>
    [DataMember]
    public double Indent
        => Depth * 16;

    /// <summary>
    /// Whether this node has children, which is the case for the root and for folders.
    /// </summary>
    [DataMember]
    public bool HasChildren
        => Children.Any();

    /// <summary>
    /// Whether the file can be opened in the editor.
    /// False for folders and for files that no longer exist on disk (deleted or missing).
    /// </summary>
    [DataMember]
    public bool CanOpen
        => !HasChildren && ChangeType is not ('D' or '!');

    /// <summary>
    /// Whether the file can be compared with its unmodified version. False for folders.
    /// </summary>
    [DataMember]
    public bool CanDiff
        => !HasChildren;

    /// <summary>
    /// Whether blame can be shown. False for folders and for files without history
    /// (added or unversioned).
    /// </summary>
    [DataMember]
    public bool CanBlame
        => !HasChildren && ChangeType is not ('A' or '?');

    /// <summary>
    /// Whether the changes can be reverted.
    /// False for the repository root, so the whole working copy cannot be reverted by accident,
    /// and for unversioned files, which have nothing to revert.
    /// </summary>
    [DataMember]
    public bool CanUndo
        => !IsRoot && ChangeType != '?';

    /// <summary>
    /// Opens the file in the Visual Studio editor.
    /// </summary>
    [DataMember]
    public IAsyncCommand OpenCommand { get; }

    /// <summary>
    /// Reverts the local changes of this node using TortoiseSVN.
    /// </summary>
    [DataMember]
    public IAsyncCommand UndoCommand { get; }

    /// <summary>
    /// Shows the revision log of this node using TortoiseSVN.
    /// </summary>
    [DataMember]
    public IAsyncCommand HistoryCommand { get; }

    /// <summary>
    /// Compares the file with its unmodified version using TortoiseSVN. Does nothing for folders.
    /// </summary>
    [DataMember]
    public IAsyncCommand DiffCommand { get; }

    /// <summary>
    /// Shows the blame (annotate) view of the file using TortoiseSVN.
    /// </summary>
    [DataMember]
    public IAsyncCommand BlameCommand { get; }

    /// <summary>
    /// Whether this node is the repository root.
    /// Set before the item is bound; it does not raise change notifications.
    /// </summary>
    internal bool IsRoot { get; set; }

    /// <summary>
    /// The full path of the file or folder this node represents.
    /// </summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>
    /// Opens <see cref="FilePath"/> as a text document in Visual Studio.
    /// </summary>
    /// <param name="commandParameter">Unused.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    private async Task OpenFile(object? commandParameter, CancellationToken cancellationToken)
        => await _extensibility.Documents().OpenTextDocumentAsync(new(FilePath), cancellationToken);

    /// <summary>
    /// Runs the TortoiseSVN <c>revert</c> command on <see cref="FilePath"/>.
    /// </summary>
    /// <param name="commandParameter">Unused.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    private async Task Undo(object? commandParameter, CancellationToken cancellationToken)
        => await _commandHelper.RunTortoiseSvnCommand(FilePath, "revert", cancellationToken: cancellationToken);

    /// <summary>
    /// Runs the TortoiseSVN <c>log</c> command on <see cref="FilePath"/>.
    /// </summary>
    /// <param name="commandParameter">Unused.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    private async Task History(object? commandParameter, CancellationToken cancellationToken)
        => await _commandHelper.RunTortoiseSvnCommand(FilePath, "log", cancellationToken: cancellationToken);

    /// <summary>
    /// Runs the TortoiseSVN <c>diff</c> command on <see cref="FilePath"/>.
    /// Does nothing for nodes with children, since folders have no single file to compare.
    /// </summary>
    /// <param name="commandParameter">Unused.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    private async Task Diff(object? commandParameter, CancellationToken cancellationToken)
    {
        if (!CanDiff)
        {
            return;
        }

        await _commandHelper.RunTortoiseSvnCommand(FilePath, "diff", cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Runs the TortoiseSVN <c>blame</c> command on <see cref="FilePath"/>.
    /// </summary>
    /// <param name="commandParameter">Unused.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    private async Task Blame(object? commandParameter, CancellationToken cancellationToken)
        => await _commandHelper.RunTortoiseSvnCommand(FilePath, "blame", cancellationToken: cancellationToken);
}