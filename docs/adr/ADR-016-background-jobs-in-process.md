# ADR-016: Background jobs run inside the API process

- **Status:** Accepted
- **Date:** 2026-11-01
- **Context slice:** Phase 2 · P2-5b (`feature/stockpilot-background-jobs`); IncidentHub's SLA escalation (Phase 3) and DevGate's usage flushing (Phase 4) will use the same host
- **Relates to:** [ADR-005](ADR-005-idempotency-key.md) (keys to purge), [ADR-015](ADR-015-inventory-ledger-guarded-updates.md) (the guarded close the expiry job reuses)

## Context

Two things must happen without a request:
1. **Reservations past their expiry must end** and give their stock back. Until then they keep holding stock nobody can use.
2. **Idempotency keys past their 24-hour retention** should be deleted, or the table grows forever.

ForgeSuite is a modular monolith, deployed as one API process for now, possibly several copies later. The developer's database is **SQL Server Express, which has no SQL Server Agent**.

## Decision

**A small periodic-job host in BuildingBlocks** (`AddPeriodicJob<TJob>`), with each job an `IPeriodicJob`:

- A `BackgroundService` per job. It runs once at start, then on a `PeriodicTimer` driven by the app's `TimeProvider`. Each run gets a **fresh DI scope**, so the job uses a DbContext exactly like a request does.
- **Errors are logged, never thrown:** one failed run doesn't stop the job or the API. On shutdown the stopping token cancels the wait and the run in progress.
- **Settings per job** from configuration: `<section>:Enabled`, `Interval`, `BatchSize`.

  | Job | Section | Default |
  |---|---|---|
  | `ExpireReservations` | `StockPilot:ReservationExpiry` | every 1 min, batches of 100 |
  | `PurgeIdempotencyRecords<StockPilotDbContext>` | `StockPilot:IdempotencyPurge` | every 15 min, batches of 1,000 |
  | `EscalateIncidents` (IncidentHub, P3-2, [ADR-017 §7](ADR-017-incident-lifecycle-and-sla.md)) | `IncidentHub:SlaEscalation` | every 1 min, batches of 100; safe in parallel through a **unique index** on escalation records (a third way to need no leader election, beside guarded updates and condition deletes) |

- **Safe with several instances, without leader election.** The expiry job ends each reservation with the *same* guarded `UPDATE … WHERE Status = 'Active' AND ExpiresAtUtc <= @now` as release and consume (ADR-015). A second instance, or a person, getting there first just makes the job skip that reservation. The purge deletes rows by an `ExpiresAtUtc` condition, so two purges can only delete the same rows once.
- **Short transactions:** one reservation per transaction; purge batches with `DELETE TOP (n)`, at most 20 batches per run (10 for expiry). A backlog is worked off over several runs instead of locking for minutes.
- **Integration tests switch both jobs off** and run them explicitly; one test starts a host with a 200 ms interval to prove the wiring.

## Consequences

- Proven by `BackgroundJobTests`:
  - two expiry runs at once over 20 due reservations → 20 `Expire` lines, not 40;
  - the job racing ten people releasing → each reservation has exactly one ending;
  - a host with the timer on expires an overdue reservation by itself;
  - the purge deletes only expired keys, in batches.
- A reservation can stay held for up to one interval (1 minute) past its expiry. Consume is already refused at the expiry moment (`reservation.expired`), so stock can't be *used* late, only *freed* late.
- **The jobs write in Development too**, to the developer's database: they expire due reservations and delete stale keys. Switch them off with `StockPilot:ReservationExpiry:Enabled=false` / `StockPilot:IdempotencyPurge:Enabled=false`.
- Jobs share the API's CPU and connection pool. That's fine at this scale; if a job ever needs more, the same `IPeriodicJob` can move to a separate worker process unchanged.

## Alternatives considered

| Option | Why not |
|---|---|
| **SQL Server Agent job** | Not available in SQL Server Express (the developer's edition); splits logic between C# and the database |
| **Hangfire / Quartz.NET** | Extra packages and their own tables for two simple periodic jobs; worth it when jobs need persistence, retries with back-off, or a dashboard (revisit in Phase 3 if escalation needs them) |
| **Expire lazily when a reservation is read** | Stock stays blocked until someone happens to look at it; "available" would depend on reads |
| **Leader election / distributed lock** (only one instance runs the job) | Unnecessary: every write the jobs make is idempotent by its guard |
| **A separate worker service** | More deployment for now; the job interface keeps that move open |
