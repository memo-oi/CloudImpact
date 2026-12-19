WITH RECURSIVE root AS (
    SELECT version, id FROM public.resources WHERE version = $1 AND id = $2
),
walk(version, node_id, hops, path) AS (
    SELECT version, id, 0, ARRAY[id] FROM root
    UNION ALL
    SELECT w.version, d.from_id, w.hops + 1, array_prepend(d.from_id, w.path)
    FROM walk w
    JOIN public.dependencies d ON d.version = w.version AND d.to_id = w.node_id
    WHERE w.hops < 4 AND NOT (d.from_id = ANY(w.path))
),
ranked AS (
    SELECT w.node_id, w.hops, w.path,
           row_number() OVER (PARTITION BY w.node_id ORDER BY w.hops, w.path COLLATE "C") AS rn
    FROM walk w
    JOIN public.resources r ON r.version = w.version AND r.id = w.node_id
    WHERE w.hops > 0 AND r.kind = 'Service'
)
SELECT ranked.path FROM root
LEFT JOIN ranked ON ranked.rn = 1
ORDER BY ranked.hops, ranked.node_id COLLATE "C";
