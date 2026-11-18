namespace DeveloperControlCenter.Domain;

public static class ScanLimits
{
    public const int MinDepth = 1;
    public const int MaxDepth = 20;
    public const int DefaultDepth = 6;
    public const int MinDirectories = 1;
    public const int MaxDirectories = 50000;
    public const int DefaultDirectories = 5000;

    public static bool IsValidDepth(int value) => value is >= MinDepth and <= MaxDepth;
    public static bool IsValidDirectoryLimit(int value) => value is >= MinDirectories and <= MaxDirectories;
    public static int ClampDepth(int value) => Math.Clamp(value, MinDepth, MaxDepth);
    public static int ClampDirectoryLimit(int value) => Math.Clamp(value, MinDirectories, MaxDirectories);
}
