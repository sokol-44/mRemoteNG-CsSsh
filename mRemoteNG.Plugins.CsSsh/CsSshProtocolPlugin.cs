using System.Runtime.Versioning;
using mRemoteNG.Connection.Protocol;
using mRemoteNG.PluginContracts;

namespace mRemoteNG.Plugins.CsSsh;

[SupportedOSPlatform("windows")]
public sealed class CsSshProtocolPlugin : IProtocolProviderPlugin
{
    public string Id => "mRp.CsSsh";

    public string DisplayName => "CsSsh Terminal (Phase 0 prototype)";

    public Version Version { get; } = new(0, 0, 1);

    public Version MinimumHostVersion { get; } = new(1, 78, 2);

    public ProtocolType SupportedProtocol => ProtocolType.SSH2;

    public void Initialize(IPluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Install resolver so two-tier layout (Plugins\mRp.CsSsh.dll + Plugins\CsSsh\...) works.
        PluginDependencyResolver.Install();
    }

    public ProtocolBase CreateProtocol()
    {
        PluginDependencyResolver.DumpSummary("before CreateProtocol");
        return new CsSshTerminalProtocol();
    }
}
