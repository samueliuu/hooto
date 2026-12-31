namespace Hooto.Tray;

internal sealed record UsageSpan(DateTime Start, DateTime End, bool Active);

internal sealed record UsageView(TimeSpan Active, TimeSpan Standby, TimeSpan Current, UsageSpan[] Today);
