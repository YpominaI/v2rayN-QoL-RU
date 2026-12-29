namespace ServiceLib.Services.CoreConfig;

internal static class DnsFallback
{
    internal static bool IsDirect(IEnumerable<RulesItem>? rules) =>
        rules?.LastOrDefault(r => r.Enabled) is { OutboundTag: Global.DirectTag } rule
        && rule.Domain is not { Count: > 0 }
        && rule.Process is not { Count: > 0 }
        && rule.InboundTag is not { Count: > 0 }
        && rule.Protocol is not { Count: > 0 }
        && (rule.Ip is not { Count: > 0 } || rule.Ip.Contains("0.0.0.0/0"))
        && rule.Port is null or "" or "0-65535"
        && rule.Network is null or "" or "tcp,udp" or "udp,tcp";
}
