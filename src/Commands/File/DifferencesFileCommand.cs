using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Commands;
using TSVN.Helpers;

namespace TSVN.Commands.File;

[VisualStudioContribution]
internal class DifferencesFileCommand(
    VisualStudioExtensibility extensibility,
    CommandHelper commandHelper) : Command(extensibility)
{
    /// <inheritdoc />
    public override CommandConfiguration CommandConfiguration => new("%TSVN.DifferencesFileCommand.DisplayName%")
    {
        Icon = new(ImageMoniker.KnownValues.Diff, IconSettings.IconAndText),
        Shortcuts = [new CommandShortcutConfiguration(ModifierKey.ControlShift, Key.S, ModifierKey.LeftAlt, Key.D)]
    };

    /// <inheritdoc />
    public override async Task ExecuteCommandAsync(IClientContext clientContext, CancellationToken cancellationToken)
    {
        var path = await FileHelper.GetPath(clientContext, cancellationToken);

        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        // Make sure the BASE text is on disk. In a working copy without local pristine
        // copies TortoiseProc doesn't fetch it and shows an empty base instead.
        await commandHelper.RunSvn(cancellationToken,
            "cat", "-r", "BASE", "--", path + "@");

        await commandHelper.RunTortoiseSvnCommand(path, "diff", cancellationToken: cancellationToken);
    }
}
