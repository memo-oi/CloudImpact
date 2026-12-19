-- Run the whole script on cloudimpact. On error, stop and ROLLBACK.
BEGIN;
DO $guard$
BEGIN
    IF current_database() <> 'cloudimpact' THEN
        RAISE EXCEPTION 'Connect to cloudimpact first';
    END IF;
END $guard$;

CREATE TABLE IF NOT EXISTS public.topologies (
    version text PRIMARY KEY,
    graph_ready boolean NOT NULL DEFAULT false
);
CREATE TABLE IF NOT EXISTS public.resources (
    version text REFERENCES public.topologies(version),
    id text,
    kind text NOT NULL CHECK (kind IN ('Service', 'Database')),
    PRIMARY KEY (version, id)
);
CREATE TABLE IF NOT EXISTS public.dependencies (
    version text,
    from_id text,
    to_id text,
    PRIMARY KEY (version, from_id, to_id),
    FOREIGN KEY (version, from_id) REFERENCES public.resources(version, id),
    FOREIGN KEY (version, to_id) REFERENCES public.resources(version, id)
);
CREATE INDEX IF NOT EXISTS dependencies_reverse_idx
    ON public.dependencies(version, to_id, from_id);

CREATE TEMP TABLE nodes_v1 (id text, kind text) ON COMMIT DROP;
INSERT INTO nodes_v1 VALUES
    ('partner-api','Service'), ('loan-api','Service'), ('payout-api','Service'),
    ('db-core','Database'), ('report-api','Service'), ('db-report','Database');
CREATE TEMP TABLE edges_v1 (from_id text, to_id text) ON COMMIT DROP;
INSERT INTO edges_v1 VALUES
    ('partner-api','loan-api'), ('partner-api','payout-api'),
    ('loan-api','db-core'), ('payout-api','db-core'), ('report-api','db-report');

DO $seed$
BEGIN
    INSERT INTO public.topologies(version) VALUES ('v1') ON CONFLICT DO NOTHING;
    IF FOUND THEN
        INSERT INTO public.resources(version,id,kind) SELECT 'v1',id,kind FROM nodes_v1;
        INSERT INTO public.dependencies(version,from_id,to_id)
            SELECT 'v1',from_id,to_id FROM edges_v1;
    END IF;
    IF (SELECT count(*) FROM public.resources WHERE version='v1') <> 6
       OR (SELECT count(*) FROM public.dependencies WHERE version='v1') <> 5
       OR EXISTS (TABLE nodes_v1 EXCEPT SELECT id,kind FROM public.resources WHERE version='v1')
       OR EXISTS (TABLE edges_v1 EXCEPT SELECT from_id,to_id FROM public.dependencies WHERE version='v1')
    THEN
        RAISE EXCEPTION 'Existing v1 differs from fixture';
    END IF;

    BEGIN
        INSERT INTO public.dependencies(version,from_id,to_id) VALUES ('v1','loan-api','missing');
        RAISE EXCEPTION 'Missing endpoint was accepted';
    EXCEPTION WHEN foreign_key_violation THEN
        NULL;
    END;
END $seed$;
COMMIT;

SELECT current_database() AS database_name,
       (SELECT count(*) FROM public.resources WHERE version='v1') AS nodes,
       (SELECT count(*) FROM public.dependencies WHERE version='v1') AS edges;
