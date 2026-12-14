using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.ProjectSystem.Query;
using TSVN.Helpers;
using TSVN.Observers;

namespace TSVN;

/// <summary>
/// Extension entry point for the VisualStudio.Extensibility extension.
/// </summary>
[VisualStudioContribution]
internal class TSVNExtension : Extension
{
    /// <inheritdoc/>
    public override ExtensionConfiguration ExtensionConfiguration => new()
    {
        LoadedWhen = ActivationConstraint.SolutionState(SolutionState.FullyLoaded),
        Metadata = new(
            id: "07fd7462-cd4b-433b-9ab5-8ad3ad87bc65",
            version: ExtensionAssemblyVersion,
            publisherName: "Samir Boulema",
            displayName: "TSVN",
            description: "Control TortoiseSVN from within Visual Studio")
        {
            MoreInfo = "https://github.com/sboulema/TSVN.Gladstone",
            ReleaseNotes = "https://github.com/sboulema/TSVN.Gladstone/releases",
            Tags = ["SVN", "Source control", "Tortoise", "Repository"],
            License = "Resources\\LICENSE",
            Icon = "Resources/Logo_512x512.png",
            PreviewImage = "Resources/tortoisesvn.png",
            InstallationTargetVersion = "[17.14,19.0)",
            DotnetTargetVersions = [DotnetTarget.Net8, DotnetTarget.Custom("net10.0")],
        },
    };

    /// <inheritdoc />
    protected override void InitializeServices(IServiceCollection serviceCollection)
    {
        base.InitializeServices(serviceCollection);

        serviceCollection.AddSingleton<CommandHelper>();
        serviceCollection.AddSingleton<FileHelper>();
        serviceCollection.AddSingleton<SvnHelper>();
        serviceCollection.AddSingleton<PendingChangesHelper>();
    }

#pragma warning disable VSEXTPREVIEW_PROJECTQUERY_TRACKING
    protected override async Task OnInitializedAsync(VisualStudioExtensibility extensibility, CancellationToken cancellationToken)
    {
        await base.OnInitializedAsync(extensibility, cancellationToken);

        var commandHelper = ServiceProvider.GetRequiredService<CommandHelper>();
        var svnHelper = ServiceProvider.GetRequiredService<SvnHelper>();

        var projects = await extensibility.Workspaces().QueryProjectsAsync(project => project, cancellationToken);

        await Task.WhenAll(projects.SelectMany(project => new[]
        {
            project.Files
                .With(f => f.Path)
                .TrackUpdatesAsync(
                    new FileTrackerObserver(
                        commandHelper,
                        svnHelper,
                        extensibility,
                        cancellationToken),
                    cancellationToken),
            project.Folders
                .With(f => f.RelativePath)
                .TrackUpdatesAsync(
                    new FolderTrackerObserver(
                        commandHelper,
                        svnHelper,
                        extensibility,
                        Path.GetDirectoryName(project.Path) ?? string.Empty,
                        cancellationToken),
                    cancellationToken),
        }));
    }
#pragma warning restore VSEXTPREVIEW_PROJECTQUERY_TRACKING
}
