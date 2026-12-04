namespace CaseClock;

public enum CaseStatus { Open, Investigating, Waiting, Resolved }
public enum Severity { High, Normal, Low }

public sealed class SupportCase
{
    public int Id { get; private set; }
    public string Reference { get; private set; } = "";
    public string Subject { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public string Queue { get; private set; } = "";
    public Severity Severity { get; private set; }
    public int BudgetMinutes { get; private set; }
    public CaseStatus Status { get; private set; }
    public int Version { get; private set; }
    public double ChargedMinutes { get; private set; }
    public DateTime CreatedUtc { get; private set; }
    public DateTime ChangedUtc { get; private set; }
    public List<CaseEvent> History { get; private set; } = [];

    private SupportCase() { }

    public SupportCase(string reference, string subject, string summary, string queue,
        Severity severity, int budgetMinutes, DateTime utc)
    {
        if (budgetMinutes is < 1 or > 10_000) throw new ArgumentOutOfRangeException(nameof(budgetMinutes));
        if (utc.Kind != DateTimeKind.Utc) throw new ArgumentException("Use UTC.", nameof(utc));
        Reference = reference;
        Subject = subject;
        Summary = summary;
        Queue = queue;
        Severity = severity;
        BudgetMinutes = budgetMinutes;
        Status = CaseStatus.Open;
        Version = 1;
        CreatedUtc = ChangedUtc = utc;
        History.Add(new(Version, null, Status, utc, "Escalation received by the Tier 2 queue."));
    }

    public IReadOnlyList<CaseStatus> Next => Status switch
    {
        CaseStatus.Open => [CaseStatus.Investigating],
        CaseStatus.Investigating => [CaseStatus.Waiting, CaseStatus.Resolved],
        CaseStatus.Waiting => [CaseStatus.Investigating],
        _ => []
    };

    public void Move(CaseStatus to, string note, int expectedVersion, DateTime utc, BusinessCalendar calendar)
    {
        if (expectedVersion != Version) throw new StaleCaseException("Someone updated this case. Reload and try again.");
        if (!Next.Contains(to)) throw new InvalidOperationException($"Cannot move from {Status} to {to}.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length > 240)
            throw new ArgumentException("An audit note of 1–240 characters is required.");
        if (utc.Kind != DateTimeKind.Utc || utc < ChangedUtc)
            throw new ArgumentException("The update timestamp cannot precede the latest event.", nameof(utc));

        ChargedMinutes += ActiveMinutes(utc, calendar);
        var before = Status;
        Status = to;
        ChangedUtc = utc;
        Version++;
        History.Add(new(Version, before, to, utc, note.Trim()));
    }

    public double ConsumedMinutes(DateTime utc, BusinessCalendar calendar) => ChargedMinutes + ActiveMinutes(utc, calendar);

    private double ActiveMinutes(DateTime utc, BusinessCalendar calendar) =>
        Status is CaseStatus.Open or CaseStatus.Investigating
            ? calendar.MinutesBetween(DateTime.SpecifyKind(ChangedUtc, DateTimeKind.Utc), utc)
            : 0;
}

public sealed class StaleCaseException(string message) : Exception(message);

public sealed class CaseEvent
{
    public long Id { get; private set; }
    public int CaseId { get; private set; }
    public int Sequence { get; private set; }
    public CaseStatus? From { get; private set; }
    public CaseStatus To { get; private set; }
    public DateTime AtUtc { get; private set; }
    public string Note { get; private set; } = "";
    private CaseEvent() { }
    internal CaseEvent(int sequence, CaseStatus? from, CaseStatus to, DateTime atUtc, string note) =>
        (Sequence, From, To, AtUtc, Note) = (sequence, from, to, atUtc, note);
}

public sealed class BusinessCalendar(TimeZoneInfo timeZone)
{
    public string ZoneId => timeZone.Id;

    public double MinutesBetween(DateTime utcStart, DateTime utcEnd)
    {
        if (utcStart.Kind != DateTimeKind.Utc || utcEnd.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Use UTC timestamps.");
        if (utcEnd <= utcStart) return 0;
        var firstDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcStart, timeZone));
        var lastDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcEnd, timeZone));
        double minutes = 0;
        for (var day = firstDay; ; day = day.AddDays(1))
        {
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                var open = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(9, 0)), timeZone);
                var close = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(17, 0)), timeZone);
                var overlapStart = utcStart > open ? utcStart : open;
                var overlapEnd = utcEnd < close ? utcEnd : close;
                if (overlapEnd > overlapStart) minutes += (overlapEnd - overlapStart).TotalMinutes;
            }
            if (day == lastDay) break;
        }
        return minutes;
    }
}
