# CaseClock

**An ASP.NET Core escalation desk that tells you how much SLA time actually counts.**

CaseClock is an independent portfolio project inspired by Tier 2 support work. Instead of another CRUD ticket list, it answers a practical question: *if a case spends a weekend with another team, how much of its support deadline is actually used?* The demo includes four fictional escalations and never uses customer or employer data.

![CaseClock dashboard showing the queue, paused SLA and audit history](docs/screenshots/caseclock-desktop.jpg)

[View the responsive mobile workflow](docs/screenshots/caseclock-mobile-showcase.jpg)

## What to try

1. Open **CC-1042**. The clock is paused, with 1h 50m of business time used and 6h 10m left on its 8-hour budget.
2. Choose **Investigating**, enter an audit note, and click **Save action**. The clock resumes for eligible business hours and a fourth event appears in the timeline.
3. Refresh. The status, version and timeline survive the reload because changes are persisted in SQLite.
4. Open **CC-1041** to see an escalation that exhausted its SLA. Filter the queue by workflow state or search by reference, subject or team.

## Run locally

Requires the **.NET 10 SDK** and operating-system time-zone data. On a minimal Linux container, install `tzdata`.

```sh
dotnet run --project src/CaseClock --urls http://127.0.0.1:5073
```

Open <http://127.0.0.1:5073>. The API, UI and seed data run locally; there are no credentials, cloud services or API keys. The default database is `src/CaseClock/caseclock.db`. To start over, stop the app and remove only that generated database and its sidecar files, or set the `CASECLOCK_DB` environment variable to a new writable file path.

```sh
dotnet run --project tests/CaseClock.Specs --configuration Release
```

The executable specs return a nonzero exit code on failure and check weekday clipping, weekends, daylight-saving transitions, fractional minutes, waiting and resolution, invalid or stale writes, and a two-writer SQLite integration case.

For a live HTTP test, start the app with a fresh disposable database, then run `python tests/http_smoke.py` (Python 3, standard library only). The test makes a real state change. It asserts that simultaneous requests with the same version produce exactly one successful update and one conflict, with no duplicate audit event.

## API

| Method | Route | Behavior |
| --- | --- | --- |
| GET | `/api/health` | Basic app health signal |
| GET | `/api/cases` | Queue summaries and SLA calculations as of that request |
| GET | `/api/cases/{id}` | Case detail, permitted next states and chronologically sequenced audit events |
| POST | `/api/cases/{id}/transitions` | Enforces the state machine and adds an audit event |

Use the numeric `id` from `GET /api/cases`; the human-facing reference is separate. For an initial **CC-1042** fixture, the current version is 3:

```json
{
  "status": "investigating",
  "note": "The simulated payment processor supplied the settlement trace.",
  "expectedVersion": 3
}
```

An obsolete version returns **409**, invalid transitions return **422**, and missing fields or blank notes return **400**. The UI sends the version it read and refreshes the case on a conflict rather than overwriting someone else's update.

## Design decisions

- **Business-time accounting.** The calendar is Monday–Friday, 09:00–17:00 in `America/New_York`, including daylight-saving changes. All event timestamps are recorded in UTC. The clock accrues only in Open or Investigating status and only for the overlap with that window. Waiting and Resolved freeze it. Remaining time is a server snapshot, not a browser countdown. Holidays are intentionally out of scope.
- **Transition audit.** A state change updates the version and appends the next sequenced event in one EF Core save. Events have a unique `(CaseId, Sequence)` key and no update or delete API. That is application-level append-only history, not a tamper-proof log against someone with database access.
- **State machine.** Open → Investigating; Investigating → Waiting or Resolved; Waiting → Investigating. A note is required for every action, and Resolved is terminal.
- **Local request boundaries.** API writes from other browser origins are rejected, and Kestrel limits requests to 8 KiB. This is not authentication; keep the demo on loopback.
- **Single local demo.** ASP.NET Core serves the API and plain HTML/CSS/JavaScript, so there is no frontend package installation. SQLite stores the cases and transitions. The database is initialized with `EnsureCreated` for a disposable demo. Production work would require migrations, authentication/authorization, per-team rules, holiday calendars and access-controlled audit retention.

This is fictional portfolio work, not a commissioned or production support system.
