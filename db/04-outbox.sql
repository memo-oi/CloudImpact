BEGIN;
CREATE TABLE IF NOT EXISTS public.outbox (
    message_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    event_id text NOT NULL REFERENCES public.incidents(event_id),
    destination text NOT NULL,
    type text NOT NULL,
    payload jsonb NOT NULL,
    sent_at timestamptz,
    attempts integer NOT NULL DEFAULT 0 CHECK (attempts >= 0),
    UNIQUE (event_id, type, destination)
);

CREATE INDEX IF NOT EXISTS outbox_pending
    ON public.outbox (destination, message_id) WHERE sent_at IS NULL;
COMMIT;
