-- Two firms of 100 people with half a year of work behind them. Every text says whose it is: "<A7>" is of person 7 of firm A,
-- "<A>" of the firm. So people.mjs sees at once when someone gets something of somebody else.
\set ON_ERROR_STOP on
SELECT set_config('session_replication_role', 'replica', false); -- history, not work: without the triggers

CREATE TEMP TABLE firm AS SELECT "TenantId" AS id, CASE WHEN "Email" LIKE '%firm-a%' THEN 'A' ELSE 'B' END AS letter
FROM "AspNetUsers" WHERE "Email" IN ('alice@firm-a.example', 'carol@firm-b.example');

-- 1 is partner and admin, 2 to 11 lead a team, the others do the work. All with the password of the demo people.
INSERT INTO "AspNetUsers"
SELECT (jsonb_populate_record(u, jsonb_build_object('Id', gen_random_uuid(), 'TenantId', f.id, 'DisplayName', format('Person <%s%s>', f.letter, n),
    'Email', lower(f.letter) || n || '@load.example', 'UserName', lower(f.letter) || n || '@load.example',
    'NormalizedEmail', f.letter || n || '@LOAD.EXAMPLE', 'NormalizedUserName', f.letter || n || '@LOAD.EXAMPLE',
    'SecurityStamp', md5(random()::text), 'ConcurrencyStamp', md5(random()::text)))).*
FROM firm f, generate_series(1, 100) n, "AspNetUsers" u
WHERE u."Email" = CASE WHEN n = 1 THEN 'petra@firm-a.example' WHEN n <= 11 THEN 'bob@firm-a.example' ELSE 'alice@firm-a.example' END;
CREATE TEMP TABLE person AS SELECT u."Id" AS id, f.id AS firm, f.letter, substring(u."Email" FROM '^.(\d+)@')::int AS n
FROM "AspNetUsers" u JOIN firm f ON f.id = u."TenantId" WHERE u."Email" LIKE '%@load.example';

INSERT INTO "Teams" SELECT (jsonb_populate_record(t, jsonb_build_object('Id', gen_random_uuid(), 'TenantId', f.id, 'Name', format('Team %s <%s>', n, f.letter)))).*
FROM (SELECT x AS t FROM "Teams" x LIMIT 1) one, firm f, generate_series(2, 11) n;
INSERT INTO "TeamMembers" SELECT (jsonb_populate_record(m, jsonb_build_object('Id', gen_random_uuid(), 'TenantId', p.firm, 'TeamId', t."Id", 'UserId', p.id, 'IsLead', p.n <= 11))).*
FROM (SELECT x AS m FROM "TeamMembers" x LIMIT 1) one, person p JOIN "Teams" t ON t."TenantId" = p.firm AND t."Name" = format('Team %s <%s>', 2 + (p.n - 2) % 10, p.letter)
WHERE p.n > 1;

INSERT INTO "Clients" ("Id", "TenantId", "ClientNumber", "Name", "EmailDomains", "FolderPatterns", "IsActive", "CreatedAt", "CreatedBy")
SELECT gen_random_uuid(), f.id, '5' || lpad(n::text, 4, '0'), format('Client %s B.V. <%s>', n, f.letter), ARRAY['client' || n || '.example'], '{}', true, now(), 'fill'
FROM firm f, generate_series(1, 1500) n;
INSERT INTO "Dossiers" SELECT (jsonb_populate_record(d, jsonb_build_object('Id', gen_random_uuid(), 'TenantId', c."TenantId", 'ClientId', c."Id", 'ServiceTypeId', s.id, 'TaxYear', year, 'Notes', NULL))).*
FROM (SELECT x AS d FROM "Dossiers" x LIMIT 1) one, "Clients" c
JOIN (SELECT "TenantId" AS firm, min("Id"::text)::uuid AS id FROM "ServiceTypes" WHERE NOT "IsInternal" GROUP BY 1) s ON s.firm = c."TenantId", generate_series(2024, 2025) year
WHERE c."Name" LIKE '%<_>';
CREATE TEMP TABLE file AS SELECT "TenantId" AS firm, "Id" AS id, row_number() OVER (PARTITION BY "TenantId" ORDER BY "Id") AS n FROM "Dossiers" WHERE "ClientId" IN (SELECT "Id" FROM "Clients" WHERE "Name" LIKE '%<_>');
CREATE INDEX ON file (firm, n);

-- 120,000 booked times: five a day, the last two weeks not yet approved.
INSERT INTO "TimeEntries" ("Id", "TenantId", "UserId", "DossierId", "WorkDate", "ActualMinutes", "ChargeBasis", "ChargedAmount", "IsBillable", "Status", "Description", "ConfirmedAt", "ApprovedByUserId", "ApprovedAt", "CreatedAt", "CreatedBy")
SELECT gen_random_uuid(), p.firm, p.id, f.id, current_date - d, 30 + 15 * i, 0, 50, true, CASE WHEN d > 14 THEN 2 ELSE 1 END, format('Work <%s%s>', p.letter, p.n), now() - d * interval '1 day',
    CASE WHEN d > 14 THEN boss.id END, CASE WHEN d > 14 THEN now() - (d - 1) * interval '1 day' END, now() - d * interval '1 day', 'fill'
FROM person p JOIN person boss ON boss.firm = p.firm AND boss.n = CASE WHEN p.n = 1 THEN 2 ELSE 1 END,
    generate_series(1, 120) d, generate_series(1, 5) i, LATERAL (SELECT id FROM file WHERE firm = p.firm AND n = 1 + (p.n * 131 + d * 17 + i) % 3000) f;

-- 480,000 captured blocks: 40 a day for 60 days.
INSERT INTO "ActivityEvents" ("Id", "TenantId", "UserId", "Source", "StartedAt", "EndedAt", "App", "Title", "ContentHash", "Signals", "CreatedAt", "CreatedBy")
SELECT gen_random_uuid(), p.firm, p.id, 0, t, t + interval '9 minutes', 'EXCEL.EXE', format('Client %s B.V. <%s%s>', 1 + (p.n * 7 + i) % 1500, p.letter, p.n),
    md5(p.id::text || t) || md5(t::text || p.n), '{}', t, 'fill'
FROM person p, generate_series(1, 60) d, generate_series(1, 40) i, LATERAL (SELECT current_date - d + interval '7 hours' + i * interval '12 minutes' AS t) x;

SELECT set_config('session_replication_role', 'origin', false);
-- 40,000 events in each audit log, through its own trigger: real numbers and hashes.
INSERT INTO "AuditEvents" ("TenantId", "At", "Action", "EntityType", "EntityId", "ActorEmail", "Before", "After", "Seq", "Hash")
SELECT f.id, now(), 'Updated', 'TimeEntry', gen_random_uuid()::text, format('Person <%s%s>', f.letter, 1 + n % 100), '{"Status": 0, "Description": "Something that was changed"}', '{"Status": 1, "Description": "Something else that it became"}', 0, ''
FROM firm f, generate_series(1, 40000) n;
ANALYZE;
