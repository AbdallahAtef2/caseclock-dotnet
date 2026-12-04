using CaseClock;
using Microsoft.EntityFrameworkCore;

var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
var calendar = new BusinessCalendar(zone);
DateTime Local(int month, int day, int hour, int minute = 0) =>
    TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, month, day, hour, minute, 0), zone);

var tests = new (string Name, Action Test)[]
{
    ("the opening and closing edges clip the interval", () => Near(480, calendar.MinutesBetween(Local(3, 5, 8), Local(3, 5, 20)))),
    ("a closed weekend contributes no minutes", () => Near(0, calendar.MinutesBetween(Local(3, 7, 10), Local(3, 8, 16)))),
    ("New York DST changes between Friday and Monday without distorting credited minutes", () =>
        Near(90, calendar.MinutesBetween(Local(3, 6, 16, 30), Local(3, 9, 10)))),
    ("sub-minute remainder is not rounded on each transition", () =>
        Near(0.5, calendar.MinutesBetween(Local(3, 5, 9), Local(3, 5, 9).AddSeconds(30)))),
    ("waiting and resolution freeze the business clock, history orders by sequence", () =>
    {
        var c = NewCase();
        c.Move(CaseStatus.Investigating, "Investigate", 1, Local(3, 6, 16, 30), calendar);
        c.Move(CaseStatus.Waiting, "Waiting on another queue", 2, Local(3, 6, 16, 45), calendar);
        Near(45, c.ConsumedMinutes(Local(3, 9, 10), calendar));
        c.Move(CaseStatus.Investigating, "Response received", 3, Local(3, 9, 10), calendar);
        c.Move(CaseStatus.Resolved, "Resolution verified", 4, Local(3, 9, 10, 30), calendar);
        Near(75, c.ConsumedMinutes(Local(3, 9, 16), calendar));
        Equal("1,2,3,4,5", string.Join(',', c.History.Select(e => e.Sequence)));
        Equal(CaseStatus.Waiting, c.History[3].From);
    }),
    ("stale version cannot alter the state or append an event", () =>
    {
        var c = NewCase();
        Throws<StaleCaseException>(()=>c.Move(CaseStatus.Investigating,"Stale write",2,Local(3,6,16,5),calendar));
        Equal(1, c.Version);
        Equal(1, c.History.Count);
    }),
    ("invalid, backwards and unexplained transitions are rejected", () =>
    {
        var c = NewCase();
        Throws<InvalidOperationException>(()=>c.Move(CaseStatus.Resolved,"Skip",1,Local(3,6,16,5),calendar));
        Throws<ArgumentException>(()=>c.Move(CaseStatus.Investigating,"Backward",1,Local(3,6,15),calendar));
        Throws<ArgumentException>(()=>c.Move(CaseStatus.Investigating,"   ",1,Local(3,6,16,5),calendar));
        Equal(CaseStatus.Open,c.Status);
    }),
    ("SQLite persists audit and rejects a competing writer without partial history", () =>
    {
        string db = Path.Combine(Path.GetTempPath(), $"caseclock-test-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<CaseStore>().UseSqlite($"Data Source={db};Pooling=False").Options;
            using (var seed = new CaseStore(options)) { seed.Database.EnsureCreated(); seed.Cases.Add(NewCase()); seed.SaveChanges(); }
            using (var a = new CaseStore(options))
            using (var b = new CaseStore(options))
            {
                var x = a.Cases.Include(c=>c.History).Single();
                var y = b.Cases.Include(c=>c.History).Single();
                x.Move(CaseStatus.Investigating,"First write",1,Local(3,6,16,5),calendar);
                y.Move(CaseStatus.Investigating,"Second write",1,Local(3,6,16,10),calendar);
                a.SaveChanges();
                Throws<DbUpdateConcurrencyException>(()=>b.SaveChanges());
            }
            using var check = new CaseStore(options);
            var persisted = check.Cases.Include(c=>c.History).Single();
            Equal(2, persisted.Version);
            Equal(2, persisted.History.Count);
            Equal("First write", persisted.History.OrderBy(e=>e.Sequence).Last().Note);
        }
        finally { File.Delete(db); }
    })
};
int failed = 0;
foreach (var test in tests)
{
    try { test.Test(); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception e) { Console.Error.WriteLine($"FAIL {test.Name}: {e}"); failed++; }
}
Console.WriteLine($"{tests.Length-failed}/{tests.Length} specs passed");
return failed == 0 ? 0 : 1;

SupportCase NewCase() => new("CC-TEST","A fictional escalation","Example","Payments",Severity.High,60,Local(3,6,16));
static void Near(double a,double b) { if (Math.Abs(a-b) > 1e-9) throw new Exception($"Expected {a}, got {b}."); }
static void Equal<T>(T a,T b) { if (!EqualityComparer<T>.Default.Equals(a,b)) throw new Exception($"Expected {a}, got {b}."); }
static void Throws<T>(Action act) where T : Exception
{
    try { act(); } catch (T) { return; }
    throw new Exception($"Expected exception {typeof(T).Name}.");
}
