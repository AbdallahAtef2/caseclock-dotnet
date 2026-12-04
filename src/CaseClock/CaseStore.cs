using Microsoft.EntityFrameworkCore;

namespace CaseClock;

public sealed class CaseStore(DbContextOptions<CaseStore> options) : DbContext(options)
{
    public DbSet<SupportCase> Cases => Set<SupportCase>();
    public DbSet<CaseEvent> Events => Set<CaseEvent>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        var support = b.Entity<SupportCase>();
        support.Property(c => c.Version).IsConcurrencyToken();
        support.HasIndex(c => c.Reference).IsUnique();
        support.Ignore(c => c.Next);
        support.HasMany(c => c.History).WithOne().HasForeignKey(e => e.CaseId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<CaseEvent>().HasIndex(e => new { e.CaseId, e.Sequence }).IsUnique();
    }

    public async Task SeedAsync(DateTime now, BusinessCalendar calendar)
    {
        await Database.EnsureCreatedAsync();
        if (await Cases.AnyAsync()) return;
        var today = TimeZoneInfo.ConvertTimeFromUtc(now, TimeZoneInfo.FindSystemTimeZoneById(calendar.ZoneId)).Date;
        // Seed from the prior business day so fixtures are valid regardless of launch time.
        var previous = today.AddDays(-1);
        while (previous.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) previous = previous.AddDays(-1);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(calendar.ZoneId);
        DateTime At(int hour, int minute = 0) => TimeZoneInfo.ConvertTimeToUtc(previous.AddHours(hour).AddMinutes(minute), zone);
        var payment = new SupportCase("CC-1042", "Duplicate settlement on a canceled booking",
            "Two captures appear in the fictional settlement export. Compare the processor reference against the canceled booking before requesting a reconciliation.",
            "Payments", Severity.High, 480, At(9, 20));
        payment.Move(CaseStatus.Investigating, "Matched the two capture entries to the same booking reference.", 1, At(9, 50), calendar);
        payment.Move(CaseStatus.Waiting, "Requested a settlement trace from the simulated processor.", 2, At(11, 10), calendar);

        var routing = new SupportCase("CC-1041", "Route correction did not reach dispatch",
            "The rider-facing route changed, but the dispatch handoff still shows the original stop. Compare both snapshots before approving the correction.",
            "Dispatch", Severity.High, 90, At(14, 20));
        routing.Move(CaseStatus.Investigating, "Reproduced the mismatch using the fixture booking.", 1, At(14, 45), calendar);

        var account = new SupportCase("CC-1040", "Dashboard access stayed active after transfer",
            "A simulated transfer left an old queue assignment visible. Review the expected permission map and record the handoff.",
            "Account access", Severity.Normal, 1200, At(15, 45));

        var billing = new SupportCase("CC-1039", "Fee explanation missing from a receipt",
            "A fictional receipt did not explain a service adjustment. The revised explanation is available in the case history.",
            "Payments", Severity.Low, 720, At(10, 30));
        billing.Move(CaseStatus.Investigating, "Checked the receipt fixture against the fee table.", 1, At(10, 55), calendar);
        billing.Move(CaseStatus.Resolved, "Verified that the corrected receipt includes the explanation.", 2, At(11, 45), calendar);

        Cases.AddRange(payment, routing, account, billing);
        await SaveChangesAsync();
    }
}
