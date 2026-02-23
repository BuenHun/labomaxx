import { useEffect, useState } from 'react';
import { motion, AnimatePresence } from 'framer-motion';
import {
  Briefcase,
  CheckCircle2,
  Clock,
  Filter,
  Loader2,
  MoreVertical,
  Play,
  RefreshCw,
  StopCircle,
  XCircle,
  ChevronDown,
  Eye,
} from 'lucide-react';
import { api, Job } from '../lib/api';
import { cn } from '../lib/utils';

const statusColors: Record<string, string> = {
  Pending: 'bg-yellow-500/10 text-yellow-500 border-yellow-500/20',
  Planning: 'bg-blue-500/10 text-blue-500 border-blue-500/20',
  Running: 'bg-blue-500/10 text-blue-500 border-blue-500/20',
  Completed: 'bg-green-500/10 text-green-500 border-green-500/20',
  Failed: 'bg-red-500/10 text-red-500 border-red-500/20',
  Cancelled: 'bg-gray-500/10 text-gray-500 border-gray-500/20',
  Paused: 'bg-orange-500/10 text-orange-500 border-orange-500/20',
};

const statusIcons: Record<string, React.ReactNode> = {
  Pending: <Clock className="h-4 w-4" />,
  Planning: <Loader2 className="h-4 w-4 animate-spin" />,
  Running: <Play className="h-4 w-4" />,
  Completed: <CheckCircle2 className="h-4 w-4" />,
  Failed: <XCircle className="h-4 w-4" />,
  Cancelled: <XCircle className="h-4 w-4" />,
  Paused: <StopCircle className="h-4 w-4" />,
};

export function Jobs() {
  const [jobs, setJobs] = useState<Job[]>([]);
  const [loading, setLoading] = useState(true);
  const [filter, setFilter] = useState<string>('');
  const [selectedJob, setSelectedJob] = useState<Job | null>(null);
  const [actionMenu, setActionMenu] = useState<string | null>(null);

  const fetchJobs = async () => {
    try {
      const data = await api.getJobs(100, filter || undefined);
      setJobs(data.items);
    } catch (error) {
      console.error('Failed to fetch jobs:', error);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchJobs();
    const interval = setInterval(fetchJobs, 5000);
    return () => clearInterval(interval);
  }, [filter]);

  const handleCancel = async (id: string) => {
    try {
      await api.cancelJob(id);
      fetchJobs();
    } catch (error) {
      console.error('Failed to cancel job:', error);
    }
    setActionMenu(null);
  };

  const handleRetry = async (id: string) => {
    try {
      await api.retryJob(id);
      fetchJobs();
    } catch (error) {
      console.error('Failed to retry job:', error);
    }
    setActionMenu(null);
  };

  const filters = ['', 'Running', 'Completed', 'Failed', 'Pending', 'Cancelled'];

  return (
    <div className="space-y-6">
      {/* Filter Bar */}
      <div className="flex items-center justify-between">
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
        <button
          onClick={fetchJobs}
          className="flex items-center gap-2 rounded-lg border border-border bg-card px-4 py-2 text-sm font-medium text-foreground transition-colors hover:bg-accent"
        >
          <RefreshCw className="h-4 w-4" />
          Refresh
        </button>
      </div>

      {/* Jobs Table */}
      <motion.div
        initial={{ opacity: 0 }}
        animate={{ opacity: 1 }}
        className="overflow-hidden rounded-2xl border border-border bg-card shadow-lg"
      >
        <table className="w-full">
          <thead className="border-b border-border bg-muted/50">
            <tr>
              <th className="px-6 py-4 text-left text-sm font-semibold text-foreground">Job</th>
              <th className="px-6 py-4 text-left text-sm font-semibold text-foreground">Status</th>
              <th className="px-6 py-4 text-left text-sm font-semibold text-foreground">Progress</th>
              <th className="px-6 py-4 text-left text-sm font-semibold text-foreground">Created</th>
              <th className="px-6 py-4 text-left text-sm font-semibold text-foreground">Duration</th>
              <th className="px-6 py-4 text-right text-sm font-semibold text-foreground">Actions</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-border">
            {loading ? (
              <tr>
                <td colSpan={6} className="px-6 py-12 text-center">
                  <Loader2 className="mx-auto h-8 w-8 animate-spin text-primary" />
                </td>
              </tr>
            ) : jobs.length === 0 ? (
              <tr>
                <td colSpan={6} className="px-6 py-12 text-center text-muted-foreground">
                  <Briefcase className="mx-auto mb-2 h-8 w-8" />
                  <p>No jobs found</p>
                </td>
              </tr>
            ) : (
              jobs.map((job, index) => (
                <motion.tr
                  key={job.id}
                  initial={{ opacity: 0, y: 10 }}
                  animate={{ opacity: 1, y: 0 }}
                  transition={{ delay: index * 0.03 }}
                  className="transition-colors hover:bg-muted/50"
                >
                  <td className="px-6 py-4">
                    <div className="max-w-md">
                      <p className="truncate font-medium text-foreground">{job.description}</p>
                      <p className="text-xs text-muted-foreground">{job.id.slice(0, 8)}...</p>
                    </div>
                  </td>
                  <td className="px-6 py-4">
                    <span className={cn('inline-flex items-center gap-2 rounded-full border px-3 py-1 text-xs font-medium', statusColors[job.status])}>
                      {statusIcons[job.status]}
                      {job.status}
                    </span>
                  </td>
                  <td className="px-6 py-4">
                    <div className="flex items-center gap-2">
                      <div className="h-2 w-24 overflow-hidden rounded-full bg-muted">
                        <div
                          className={cn(
                            'h-full transition-all',
                            job.status === 'Completed' ? 'bg-green-500' : job.status === 'Failed' ? 'bg-red-500' : 'bg-primary'
                          )}
                          style={{ width: `${job.progress}%` }}
                        />
                      </div>
                      <span className="text-sm text-muted-foreground">{job.progress}%</span>
                    </div>
                  </td>
                  <td className="px-6 py-4 text-sm text-muted-foreground">
                    {new Date(job.createdAt).toLocaleString()}
                  </td>
                  <td className="px-6 py-4 text-sm text-muted-foreground">
                    {job.completedAt
                      ? `${Math.round((new Date(job.completedAt).getTime() - new Date(job.createdAt).getTime()) / 1000)}s`
                      : job.status === 'Running'
                      ? 'In progress...'
                      : '-'}
                  </td>
                  <td className="px-6 py-4 text-right">
                    <div className="relative">
                      <button
                        onClick={() => setActionMenu(actionMenu === job.id ? null : job.id)}
                        className="rounded-lg p-2 text-muted-foreground transition-colors hover:bg-muted"
                      >
                        <MoreVertical className="h-4 w-4" />
                      </button>
                      <AnimatePresence>
                        {actionMenu === job.id && (
                          <motion.div
                            initial={{ opacity: 0, scale: 0.95 }}
                            animate={{ opacity: 1, scale: 1 }}
                            exit={{ opacity: 0, scale: 0.95 }}
                            className="absolute right-0 top-full z-10 mt-1 w-40 overflow-hidden rounded-xl border border-border bg-card shadow-lg"
                          >
                            <button
                              onClick={() => setSelectedJob(job)}
                              className="flex w-full items-center gap-2 px-4 py-2 text-sm text-foreground transition-colors hover:bg-muted"
                            >
                              <Eye className="h-4 w-4" />
                              View Details
                            </button>
                            {(job.status === 'Running' || job.status === 'Pending') && (
                              <button
                                onClick={() => handleCancel(job.id)}
                                className="flex w-full items-center gap-2 px-4 py-2 text-sm text-destructive transition-colors hover:bg-muted"
                              >
                                <StopCircle className="h-4 w-4" />
                                Cancel
                              </button>
                            )}
                            {job.status === 'Failed' && (
                              <button
                                onClick={() => handleRetry(job.id)}
                                className="flex w-full items-center gap-2 px-4 py-2 text-sm text-foreground transition-colors hover:bg-muted"
                              >
                                <RefreshCw className="h-4 w-4" />
                                Retry
                              </button>
                            )}
                          </motion.div>
                        )}
                      </AnimatePresence>
                    </div>
                  </td>
                </motion.tr>
              ))
            )}
          </tbody>
        </table>
      </motion.div>

      {/* Job Detail Modal */}
      <AnimatePresence>
        {selectedJob && (
          <motion.div
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 backdrop-blur-sm"
            onClick={() => setSelectedJob(null)}
          >
            <motion.div
              initial={{ scale: 0.9, y: 20 }}
              animate={{ scale: 1, y: 0 }}
              exit={{ scale: 0.9, y: 20 }}
              className="m-4 max-h-[80vh] w-full max-w-2xl overflow-auto rounded-2xl border border-border bg-card p-6 shadow-2xl"
              onClick={(e) => e.stopPropagation()}
            >
              <div className="flex items-start justify-between">
                <div>
                  <h3 className="text-xl font-semibold text-foreground">Job Details</h3>
                  <p className="text-sm text-muted-foreground">{selectedJob.id}</p>
                </div>
                <button
                  onClick={() => setSelectedJob(null)}
                  className="rounded-lg p-2 text-muted-foreground transition-colors hover:bg-muted"
                >
                  <XCircle className="h-5 w-5" />
                </button>
              </div>
              <div className="mt-6 space-y-4">
                <div>
                  <label className="text-sm font-medium text-muted-foreground">Description</label>
                  <p className="mt-1 text-foreground">{selectedJob.description}</p>
                </div>
                <div className="grid grid-cols-2 gap-4">
                  <div>
                    <label className="text-sm font-medium text-muted-foreground">Status</label>
                    <p className="mt-1">
                      <span className={cn('inline-flex items-center gap-2 rounded-full border px-3 py-1 text-xs font-medium', statusColors[selectedJob.status])}>
                        {statusIcons[selectedJob.status]}
                        {selectedJob.status}
                      </span>
                    </p>
                  </div>
                  <div>
                    <label className="text-sm font-medium text-muted-foreground">Steps</label>
                    <p className="mt-1 text-foreground">{selectedJob.stepCount} steps</p>
                  </div>
                  <div>
                    <label className="text-sm font-medium text-muted-foreground">Created</label>
                    <p className="mt-1 text-foreground">{new Date(selectedJob.createdAt).toLocaleString()}</p>
                  </div>
                  <div>
                    <label className="text-sm font-medium text-muted-foreground">Completed</label>
                    <p className="mt-1 text-foreground">
                      {selectedJob.completedAt ? new Date(selectedJob.completedAt).toLocaleString() : '-'}
                    </p>
                  </div>
                </div>
                {selectedJob.error && (
                  <div className="rounded-xl bg-destructive/10 p-4">
                    <label className="text-sm font-medium text-destructive">Error</label>
                    <p className="mt-1 text-sm text-destructive">{selectedJob.error.message}</p>
                  </div>
                )}
              </div>
            </motion.div>
          </motion.div>
        )}
      </AnimatePresence>
    </div>
  );
}
