using System.Text.Json;
using System.Text.Json.Serialization;
using CaseClock;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

const string zoneId = "America/New_York";
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 8 * 1024);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(
    new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false)));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new BusinessCalendar(TimeZoneInfo.FindSystemTimeZoneById(zoneId)));
string db = builder.Configuration["CASECLOCK_DB"] ?? Path.Combine(builder.Environment.ContentRootPath, "caseclock.db");
builder.Services.AddDbContext<CaseStore>(o => o.UseSqlite(new SqliteConnectionStringBuilder { DataSource = db }.ConnectionString));

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<CaseStore>().SeedAsync(
        scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime,
        scope.ServiceProvider.GetRequiredService<BusinessCalendar>());

// The UI and API share an origin. Block browser-originated writes from other origins.
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (HttpMethods.IsPost(request.Method) && request.Path.StartsWithSegments("/api")
        && request.Headers.TryGetValue("Origin", out var origin)
        && !string.Equals(origin.ToString(), $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
    {
        await Results.Problem("Cross-origin writes are not accepted.", statusCode: 403).ExecuteAsync(context);
        return;
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
var api = app.MapGroup("/api");
api.MapGet("/health", () => Results.Ok(new { status = "ok" }));
api.MapGet("/cases", async (CaseStore store, TimeProvider time, BusinessCalendar cal, CancellationToken ct) =>
{
    var now = time.GetUtcNow().UtcDateTime;
    var items = await store.Cases.AsNoTracking().OrderByDescending(x => x.Reference).ToListAsync(ct);
    return Results.Ok(new { observedUtc = now, timeZone = cal.ZoneId, workingWindow = "Mon–Fri, 09:00–17:00",
        cases = items.Select(x => ToView(x, now, cal, false)) });
});
api.MapGet("/cases/{id:int}", async (int id, CaseStore store, TimeProvider time, BusinessCalendar cal, CancellationToken ct) =>
{
    var item = await store.Cases.AsNoTracking().Include(c => c.History).SingleOrDefaultAsync(c => c.Id == id, ct);
    return item is null ? Results.NotFound() : Results.Ok(ToView(item, time.GetUtcNow().UtcDateTime, cal, true));
});
api.MapPost("/cases/{id:int}/transitions", async (int id, TransitionRequest input, CaseStore store, TimeProvider time,
    BusinessCalendar cal, CancellationToken ct) =>
{
    var item = await store.Cases.Include(c => c.History).SingleOrDefaultAsync(c => c.Id == id, ct);
    if (item is null) return Results.NotFound();
    if (input.ExpectedVersion < 1 || input.Status is null || input.Note is null)
        return Results.Problem("Status, note, and a positive expectedVersion are required.", statusCode: 400);
    var now = time.GetUtcNow().UtcDateTime;
    try
    {
        item.Move(input.Status.Value, input.Note, input.ExpectedVersion, now, cal);
        await store.SaveChangesAsync(ct);
        return Results.Ok(ToView(item, now, cal, true));
    }
    catch (StaleCaseException e) { return Results.Problem(e.Message, statusCode: 409); }
    catch (DbUpdateConcurrencyException) { return Results.Problem("The case changed during this update. Reload and try again.", statusCode: 409); }
    catch (InvalidOperationException e) { return Results.Problem(e.Message, statusCode: 422); }
    catch (ArgumentException e) { return Results.Problem(e.Message, statusCode: 400); }
});

app.Run();

static object ToView(SupportCase c, DateTime observed, BusinessCalendar cal, bool includeHistory)
{
    var charged = c.ConsumedMinutes(observed, cal);
    var remaining = c.BudgetMinutes - charged;
    var state = c.Status switch
    {
        CaseStatus.Resolved => "stopped", CaseStatus.Waiting => "paused",
        _ when remaining <= 0 => "overdue", _ => "running"
    };
    return new
    {
        c.Id, c.Reference, c.Subject, c.Summary, c.Queue, c.Severity, c.Status, c.Version, c.BudgetMinutes,
        consumedMinutes = Math.Round(charged, 2), remainingMinutes = Math.Round(remaining, 2),
        clockState = state, wasBreached = remaining <= 0, observedUtc = observed,
        createdUtc = DateTime.SpecifyKind(c.CreatedUtc, DateTimeKind.Utc), next = c.Next,
        history = includeHistory ? c.History.OrderBy(e => e.Sequence).Select(e => new
        {
            e.Sequence, e.From, e.To, atUtc = DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc), e.Note
        }).ToArray() : null
    };
}

public sealed record TransitionRequest(CaseStatus? Status, string? Note, int ExpectedVersion);
