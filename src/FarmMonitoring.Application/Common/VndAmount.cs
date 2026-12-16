namespace FarmMonitoring.Application.Common;

public static class VndAmount
{
    // VND amounts must round-trip as safe integers in the web client.
    public const long Maximum = 9_007_199_254_740_991;
}
