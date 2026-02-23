import { useEffect, useState } from 'react';
import { motion } from 'framer-motion';
import {
  ScrollText,
  Filter,
  RefreshCw,
  Loader2,
  AlertCircle,
  AlertTriangle,
  Info,
  Bug,
  ChevronDown,
  ExternalLink,
} from 'lucide-react';
import { api, LogEntry } from '../lib/api';
import { cn } from '../lib/utils';

const severityColors: Record<string, string> = {
  Debug: 'bg-gray-500/10 text-gray-500 border-gray-500/20',
  Information: 'bg-blue-500/10 text-blue-500 border-blue-500/20',
  Warning: 'bg-yellow-500/10 text-yellow-500 border-yellow-500/20',
  Error: 'bg-red-500/10 text-red-500 border-red-500/20',
  Critical: 'bg-purple-500/10 text-purple-500 border-purple-500/20',
};

const severityIcons: Record<string, React.ReactNode> = {
  Debug: <Bug className="h-4 w-4" />,
  Information: <Info className="h-4 w-4" />,
  Warning: <AlertTriangle className="h-4 w-4" />,
  Error: <AlertCircle className="h-4 w-4" />,
  Critical: <AlertCircle className="h-4 w-4" />,
};

export function Logs() {
  const [logs, setLogs] = useState<LogEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [filter, setFilter] = useState<string>('');
  const [expandedLog, setExpandedLog] = useState<string | null>(null);
  const [autoRefresh, setAutoRefresh] = useState(true);

  const fetchLogs = async () => {
    try {
      const data = await api.getLogs(200, filter || undefined);
      setLogs(data.items);
    } catch (error) {
      console.error('Failed to fetch logs:', error);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchLogs();
    if (autoRefresh) {
      const interval = setInterval(fetchLogs, 3000);
      return () => clearInterval(interval);
    }
  }, [filter, autoRefresh]);

  const filters = ['', 'Debug', 'Information', 'Warning', 'Error', 'Critical'];

  return (
    <div className="space-y-6">
      {/* Header */}
      <div className="flex items-center justify-between">
        <div>
          <h2 className="text-2xl font-bold text-foreground">Audit Logs</h2>
          <p className="text-muted-foreground">Monitor system events and activities</p>
        </div>
        <div className="flex items-center gap-3">
          <label className="flex items-center gap-2 text-sm text-muted-foreground">
            <input
              type="checkbox"
              checked={autoRefresh}
              onChange={(e) => setAutoRefresh(e.target.checked)}
              className="h-4 w-4 rounded border-border text-primary focus:ring-primary"
            />
            Auto-refresh
          </label>
          <button
            onClick={fetchLogs}
            className="flex items-center gap-2 rounded-lg border border-border bg-card px-4 py-2 text-sm font-medium text-foreground transition-colors hover:bg-accent"
          >
            <RefreshCw className={cn('h-4 w-4', autoRefresh && 'animate-spin')} />
            Refresh
          </button>
        </div>
      </div>

      {/* Filter Bar */}
      <div className="flex items-center gap-2">
        <Filter className="h-5 w-5 text-muted-foreground" />
        <div className="flex gap-2">
          {filters.map((f) => (
            <button
              key={f}
              onClick={() => setFilter(f)}
              className={cn(
                'rounded-lg px-4 py-2 text-sm font-medium transition-all',
                filter === f
                  ? 'bg-primary text-primary-foreground'
                  : 'bg-muted text-muted-foreground hover:bg-accent'
              )}
            >
              {f || 'All'}
            </button>
          ))}
        </div>
      </div>

      {/* Logs List */}
      <motion.div
        initial={{ opacity: 0 }}
        animate={{ opacity: 1 }}
        className="overflow-hidden rounded-2xl border border-border bg-card shadow-lg"
      >
        {loading ? (
          <div className="flex items-center justify-center py-12">
            <Loader2 className="h-8 w-8 animate-spin text-primary" />
          </div>
        ) : logs.length === 0 ? (
          <div className="flex flex-col items-center justify-center py-12 text-muted-foreground">
            <ScrollText className="mb-2 h-8 w-8" />
            <p>No logs found</p>
          </div>
        ) : (
          <div className="divide-y divide-border">
            {logs.map((log, index) => (
              <motion.div
                key={log.id}
                initial={{ opacity: 0, x: -20 }}
                animate={{ opacity: 1, x: 0 }}
                transition={{ delay: index * 0.02 }}
                className="transition-colors hover:bg-muted/50"
              >
                <div
                  className="flex cursor-pointer items-center gap-4 p-4"
                  onClick={() => setExpandedLog(expandedLog === log.id ? null : log.id)}
                >
                  {/* Severity Icon */}
                  <div className={cn('rounded-lg border p-2', severityColors[log.severity])}>
                    {severityIcons[log.severity]}
                  </div>

                  {/* Log Info */}
                  <div className="flex-1 min-w-0">
                    <div className="flex items-center gap-3">
                      <span className={cn('inline-flex items-center rounded-full border px-2 py-0.5 text-xs font-medium', severityColors[log.severity])}>
                        {log.severity}
                      </span>
                      <span className="rounded-full bg-muted px-2 py-0.5 text-xs font-medium text-muted-foreground">
                        {log.eventType}
                      </span>
                      <span className="text-xs text-muted-foreground">
                        {log.source}
                      </span>
                    </div>
                    <p className="mt-1 truncate text-sm text-foreground">
                      {log.description}
                    </p>
                  </div>

                  {/* Timestamp */}
                  <div className="flex items-center gap-2 text-sm text-muted-foreground">
                    <span>{new Date(log.timestamp).toLocaleString()}</span>
                    <ChevronDown
                      className={cn(
                        'h-4 w-4 transition-transform',
                        expandedLog === log.id && 'rotate-180'
                      )}
                    />
                  </div>
                </div>

                {/* Expanded Details */}
                {expandedLog === log.id && (
                  <motion.div
                    initial={{ height: 0, opacity: 0 }}
                    animate={{ height: 'auto', opacity: 1 }}
                    exit={{ height: 0, opacity: 0 }}
                    className="border-t border-border bg-muted/30 px-4 py-4"
                  >
                    <div className="grid gap-4 md:grid-cols-2">
                      <div>
                        <label className="text-xs font-medium text-muted-foreground">Log ID</label>
                        <p className="mt-1 font-mono text-sm text-foreground">{log.id}</p>
                      </div>
                      <div>
                        <label className="text-xs font-medium text-muted-foreground">Event Type</label>
                        <p className="mt-1 text-sm text-foreground">{log.eventType}</p>
                      </div>
                      <div>
                        <label className="text-xs font-medium text-muted-foreground">Source</label>
                        <p className="mt-1 text-sm text-foreground">{log.source}</p>
                      </div>
                      <div>
                        <label className="text-xs font-medium text-muted-foreground">Timestamp</label>
                        <p className="mt-1 text-sm text-foreground">
                          {new Date(log.timestamp).toISOString()}
                        </p>
                      </div>
                      {log.jobId && (
                        <div className="md:col-span-2">
                          <label className="text-xs font-medium text-muted-foreground">Related Job</label>
                          <div className="mt-1 flex items-center gap-2">
                            <span className="font-mono text-sm text-foreground">{log.jobId}</span>
                            <a
                              href={`/jobs?id=${log.jobId}`}
                              className="inline-flex items-center gap-1 text-xs text-primary hover:underline"
                            >
                              View Job
                              <ExternalLink className="h-3 w-3" />
                            </a>
                          </div>
                        </div>
                      )}
                      <div className="md:col-span-2">
                        <label className="text-xs font-medium text-muted-foreground">Full Description</label>
                        <p className="mt-1 whitespace-pre-wrap rounded-lg bg-background p-3 text-sm text-foreground">
                          {log.description}
                        </p>
                      </div>
                    </div>
                  </motion.div>
                )}
              </motion.div>
            ))}
          </div>
        )}
      </motion.div>

      {/* Log count */}
      <div className="text-center text-sm text-muted-foreground">
        Showing {logs.length} log entries
      </div>
    </div>
  );
}
