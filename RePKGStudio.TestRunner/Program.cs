using RePKGStudio.Core;

Console.WriteLine("WallpaperPNG Studio Core Diagnostic Runner");

var summary = SteamScanner.ScanFullWorkshopState();
Console.WriteLine($"Workshop directories found: {summary.WorkshopDirs.Count}");
foreach (var dir in summary.WorkshopDirs)
{
    Console.WriteLine($"  - {dir}");
}

Console.WriteLine($"Steam accounts detected: {summary.Accounts.Count} (Active: {summary.ActiveAccountId32 ?? "none"})");
foreach (var acc in summary.Accounts)
{
    Console.WriteLine($"  - {acc.PersonaName} ({acc.AccountId32}) Active={acc.IsActive}: {acc.SubscribedCount} subscribed");
}

Console.WriteLine($"Total wallpaper items scanned: {summary.Items.Count}");
