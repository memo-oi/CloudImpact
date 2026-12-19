-- Change the two values below to query another topology or failed resource.
WITH RECURSIVE
input(version, root_id) AS (VALUES ('v1'::text, 'db-core'::text)),
walk(version, node_id, hops, path) AS (
    SELECT r.version, r.id, 0, ARRAY[r.id]
    FROM public.resources r
    JOIN input i ON (r.version, r.id) = (i.version, i.root_id)

    UNION ALL

    -- Walk backwards, keeping the path ordered from service to root.
    SELECT w.version, d.from_id, w.hops + 1, array_prepend(d.from_id, w.path)
    FROM walk w
    JOIN public.dependencies d ON d.version = w.version AND d.to_id = w.node_id
    WHERE w.hops < 4 AND NOT (d.from_id = ANY(w.path))
),
ranked AS (
    SELECT w.node_id AS service_id, w.hops, w.path,
           row_number() OVER (
               PARTITION BY w.node_id ORDER BY w.hops, w.path COLLATE "C"
           ) AS position_in_service
    FROM walk w
    JOIN public.resources r ON r.version = w.version AND r.id = w.node_id
    WHERE w.hops > 0 AND r.kind = 'Service'
)
SELECT service_id, hops, path
FROM ranked
WHERE position_in_service = 1
ORDER BY hops, service_id COLLATE "C";
