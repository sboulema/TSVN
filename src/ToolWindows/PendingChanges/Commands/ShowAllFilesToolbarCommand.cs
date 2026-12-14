using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using TSVN.Helpers;

namespace TSVN.ToolWindows.PendingChanges.Commands;

[VisualStudioContribution]
internal class ShowAllFilesToolbarCommand(VisualStudioExtensibility extensibility)
    : ToggleCommand(extensibility)
{
    private readonly VisualStudioExtensibility _extensibility = extensibility;

    /// <inheritdoc />
    public override CommandConfiguration CommandConfiguration => new("%TSVN.ShowAllFilesToolbarCommand.DisplayName%")
    {
        Icon = new(ImageMoniker.KnownValues.ShowAllFiles, IconSettings.IconOnly),
        Flags = CommandFlags.CanToggle,
    };

    /// <inheritdoc />
    public override async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await base.InitializeAsync(cancellationToken);

        var options = await OptionsHelper.GetOptions(_extensibility, cancellationToken);

        IsChecked = options.ShowAllFiles;
    }

    /// <inheritdoc />
    public override async Task ExecuteCommandAsync(IClientContext clientContext, CancellationToken cancellationToken)
    {
        var options = await OptionsHelper.GetOptions(_extensibility, cancellationToken);

        options.ShowAllFiles = !options.ShowAllFiles;

        await OptionsHelper.SaveOptions(options, _extensibility, cancellationToken);

        IsChecked = options.ShowAllFiles;

        await RefreshToolWindow(clientContext, cancellationToken);
    }

    private static async Task RefreshToolWindow(IClientContext clientContext, CancellationToken cancellationToken)
    {
        if (clientContext
            .Extensibility
            .Shell()
            .GetToolWindow<PendingChangesToolWindow>() is not PendingChangesToolWindow toolWindow)
        {
            return;
        }

        await toolWindow.Refresh(cancellationToken, clientContext);
    }
}
