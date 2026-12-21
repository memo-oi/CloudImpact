BEGIN;
CREATE TABLE IF NOT EXISTS public.incidents (
    event_id text PRIMARY KEY,
    version text NOT NULL,
    resource_id text NOT NULL,
    observed_at timestamptz NOT NULL,
    received_at timestamptz NOT NULL DEFAULT now(),
    completed_at timestamptz,
    status text NOT NULL DEFAULT 'Pending' CHECK (status IN ('Pending','Completed','Failed')),
    FOREIGN KEY (version, resource_id) REFERENCES public.resources(version,id)
);

CREATE TABLE IF NOT EXISTS public.impacts (
    event_id text REFERENCES public.incidents(event_id),
    service_id text,
    path text[] NOT NULL,
    hops integer GENERATED ALWAYS AS (cardinality(path)-1) STORED,
    PRIMARY KEY (event_id, service_id),
    CHECK (cardinality(path) BETWEEN 2 AND 5 AND path[1] = service_id)
);
COMMIT;
