-- 50,000 captured blocks of one colleague, copied from a real one.
INSERT INTO "ActivityEvents"
SELECT (jsonb_populate_record(a, jsonb_build_object('Id', gen_random_uuid(), 'UserId', u."Id", 'DeviceId', NULL,
    'StartedAt', now() - n * interval '20 seconds' - interval '1 day', 'EndedAt', now() - n * interval '20 seconds' - interval '1 day' + interval '15 seconds',
    'Title', 'Window ' || md5(n::text), 'ContentHash', md5(n::text) || md5((-n)::text)))).*
FROM "ActivityEvents" a, "AspNetUsers" u, generate_series(1, 50000) n
WHERE a."Id" = (SELECT "Id" FROM "ActivityEvents" LIMIT 1) AND u."Email" = 'bob@firm-a.example';
