namespace ServiceLib.Models.Dto;

public sealed record AvailabilityCheckResult(int Time, string Ip, ExitInfo? Exit = null)
{
    public string? GetValidIp() => Ip == Global.None ? null : Ip;
}
