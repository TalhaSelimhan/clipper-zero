namespace ClipperZero.Core;

public static class RelativeTime
{
    public static string Describe(DateTimeOffset time, DateTimeOffset now)
    {
        var age = now - time;
        return age switch
        {
            { TotalSeconds: < 1 } => "now",
            { TotalMinutes: < 1 } => $"{(int)age.TotalSeconds}s ago",
            { TotalHours: < 1 } => $"{(int)age.TotalMinutes}m ago",
            { TotalDays: < 1 } => $"{(int)age.TotalHours}h ago",
            { TotalDays: < 7 } => $"{(int)age.TotalDays}d ago",
            { TotalDays: < 30 } => $"{(int)(age.TotalDays / 7)}w ago",
            { TotalDays: < 365 } => $"{(int)(age.TotalDays / 30)}mo ago",
            _ => $"{(int)(age.TotalDays / 365)}y ago",
        };
    }
}
