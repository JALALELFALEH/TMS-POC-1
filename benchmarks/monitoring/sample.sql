SELECT jsonb_build_object(
  'maxConnections',current_setting('max_connections')::int,
  'runtime', (SELECT jsonb_build_object('total',count(*),'active',count(*) FILTER (WHERE state='active'),
    'idle',count(*) FILTER (WHERE state='idle'),'idleInTransaction',count(*) FILTER (WHERE state LIKE 'idle in transaction%'),
    'lockWait',count(*) FILTER (WHERE wait_event_type='Lock'),
    'longestTransactionMs',coalesce(max(extract(epoch FROM clock_timestamp()-xact_start)*1000),0))
    FROM pg_stat_activity WHERE datname=current_database() AND usename='tmspro_poc_runtime'),
  'waitEvents',(SELECT coalesce(jsonb_object_agg(event,n),'{}'::jsonb) FROM (
    SELECT wait_event_type||':'||wait_event event,count(*) n FROM pg_stat_activity
    WHERE datname=current_database() AND usename='tmspro_poc_runtime' AND wait_event IS NOT NULL GROUP BY 1) s),
  'db',(SELECT to_jsonb(s) FROM pg_stat_database s WHERE datname=current_database()),
  'wal',(SELECT to_jsonb(w) FROM pg_stat_wal w),
  'tables',(SELECT jsonb_object_agg(relname,jsonb_build_object('seq',seq_scan,'idx',idx_scan,
    'vacuum',autovacuum_count,'analyze',autoanalyze_count,'relationBytes',pg_relation_size(relid),
    'indexBytes',pg_indexes_size(relid))) FROM pg_stat_user_tables WHERE schemaname='tmspro'));
