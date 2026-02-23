import { useEffect, useState } from 'react';
import { motion } from 'framer-motion';
import {
  Briefcase,
  CheckCircle2,
  DollarSign,
  Plug,
  Plus,
  Loader2,
  Play,
  Clock,
  XCircle,
  Send,
} from 'lucide-react';
import { api, DashboardStats, Job } from '../lib/api';
import { cn } from '../lib/utils';

const statusColors: Record<string, string> = {
  Pending: 'bg-yellow-500/10 text-yellow-500 border-yellow-500/20',
  Planning: 'bg-blue-500/10 text-blue-500 border-blue-500/20',
  Running: 'bg-blue-500/10 text-blue-500 border-blue-500/20',
  Completed: 'bg-green-500/10 text-green-500 border-green-500/20',
  Failed: 'bg-red-500/10 text-red-500 border-red-500/20',
  Cancelled: 'bg-gray-500/10 text-gray-500 border-gray-500/20',
};

const statusIcons: Record<string, React.ReactNode> = {
  Pending: <Clock className="h-4 w-4" />,
  Planning: <Loader2 className="h-4 w-4 animate-spin" />,
  Running: <Play className="h-4 w-4" />,
  Completed: <CheckCircle2 className="h-4 w-4" />,
  Failed: <XCircle className="h-4 w-4" />,
  Cancelled: <XCircle className="h-4 w-4" />,
};

export function Dashboard() {
  const [stats, setStats] = useState<DashboardStats | null>(null);
  const [jobs, setJobs] = useState<Job[]>([]);
  const [loading, setLoading] = useState(true);
  const [newGoal, setNewGoal] = useState('');
  const [submitting, setSubmitting] = useState(false);

  const fetchData = async () => {
    try {
      const [statsData, jobsData] = await Promise.all([
        api.getDashboardStats(),
        api.getJobs(10),
      ]);
      setStats(statsData);
      setJobs(jobsData.items);
    } catch (error) {
      console.error('Failed to fetch data:', error);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchData();
    const interval = setInterval(fetchData, 5000);
    return () => clearInterval(interval);
  }, []);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newGoal.trim() || submitting) return;

    setSubmitting(true);
    try {
      await api.createJob(newGoal);
      setNewGoal('');
      fetchData();
    } catch (error) {
      console.error('Failed to create job:', error);
    } finally {
      setSubmitting(false);
    }
  };

  const statCards = [
    { label: 'Active Jobs', value: stats?.activeJobs ?? 0, icon: Briefcase, color: 'text-blue-500' },
    { label: 'Completed Today', value: stats?.completedToday ?? 0, icon: CheckCircle2, color: 'text-green-500' },
    { label: 'Budget Remaining', value: `${stats?.budgetRemaining ?? 0}%`, icon: DollarSign, color: 'text-yellow-500' },
    { label: 'Active Plugins', value: stats?.activePlugins ?? 0, icon: Plug, color: 'text-purple-500' },
  ];

  if (loading) {
    return (
      <div className="flex h-[60vh] items-center justify-center">
        <Loader2 className="h-8 w-8 animate-spin text-primary" />
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Goal Input */}
      <motion.div
        initial={{ opacity: 0, y: -20 }}
        animate={{ opacity: 1, y: 0 }}
        className="rounded-2xl border border-border bg-card p-6 shadow-xl"
      >
        <h3 className="mb-4 text-lg font-semibold text-foreground">Create New Goal</h3>
        <form onSubmit={handleSubmit} className="flex gap-4">
          <input
            type="text"
            value={newGoal}
            onChange={(e) => setNewGoal(e.target.value)}
            placeholder="What would you like me to do? (e.g., 'Calculate the factorial of 10')"
            className="flex-1 rounded-xl border border-input bg-background px-4 py-3 text-foreground placeholder:text-muted-foreground focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20"
          />
          <button
            type="submit"
            disabled={submitting || !newGoal.trim()}
            className="flex items-center gap-2 rounded-xl bg-primary px-6 py-3 font-medium text-primary-foreground transition-all hover:bg-primary/90 disabled:cursor-not-allowed disabled:opacity-50"
          >
            {submitting ? (
              <Loader2 className="h-5 w-5 animate-spin" />
            ) : (
              <Send className="h-5 w-5" />
            )}
            Submit
          </button>
        </form>
      </motion.div>

      {/* Stats Grid */}
      <div className="grid gap-4 md:grid-cols-2 lg:grid-cols-4">
        {statCards.map((stat, index) => (
          <motion.div
            key={stat.label}
            initial={{ opacity: 0, y: 20 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ delay: index * 0.1 }}
            className="rounded-2xl border border-border bg-card p-6 shadow-lg transition-all hover:shadow-xl"
          >
            <div className="flex items-center justify-between">
              <div>
                <p className="text-sm text-muted-foreground">{stat.label}</p>
                <p className="mt-1 text-3xl font-bold text-foreground">{stat.value}</p>
              </div>
              <div className={cn('rounded-xl bg-muted p-3', stat.color)}>
                <stat.icon className="h-6 w-6" />
              </div>
            </div>
          </motion.div>
        ))}
      </div>

      {/* Recent Jobs */}
      <motion.div
        initial={{ opacity: 0, y: 20 }}
        animate={{ opacity: 1, y: 0 }}
        transition={{ delay: 0.4 }}
        className="rounded-2xl border border-border bg-card shadow-lg"
      >
        <div className="flex items-center justify-between border-b border-border p-6">
          <h3 className="text-lg font-semibold text-foreground">Recent Jobs</h3>
          <a
            href="/jobs"
            className="text-sm text-primary hover:underline"
          >
            View All
          </a>
        </div>
        <div className="divide-y divide-border">
          {jobs.length === 0 ? (
            <div className="flex flex-col items-center justify-center py-12 text-muted-foreground">
              <Briefcase className="mb-2 h-8 w-8" />
              <p>No jobs yet. Create your first goal above!</p>
            </div>
          ) : (
            jobs.map((job, index) => (
              <motion.div
                key={job.id}
                initial={{ opacity: 0, x: -20 }}
                animate={{ opacity: 1, x: 0 }}
                transition={{ delay: 0.5 + index * 0.05 }}
                className="flex items-center justify-between p-4 transition-colors hover:bg-muted/50"
              >
                <div className="flex items-center gap-4">
                  <div className={cn('rounded-lg border p-2', statusColors[job.status])}>
                    {statusIcons[job.status]}
                  </div>
                  <div>
                    <p className="font-medium text-foreground">{job.description}</p>
                    <p className="text-sm text-muted-foreground">
                      {new Date(job.createdAt).toLocaleString()}
                    </p>
                  </div>
                </div>
                <div className="flex items-center gap-4">
                  {job.status === 'Running' && (
                    <div className="flex items-center gap-2">
                      <div className="h-2 w-24 overflow-hidden rounded-full bg-muted">
                        <div
                          className="h-full bg-primary transition-all"
                          style={{ width: `${job.progress}%` }}
                        />
                      </div>
                      <span className="text-sm text-muted-foreground">{job.progress}%</span>
                    </div>
                  )}
                  <span className={cn('rounded-full border px-3 py-1 text-xs font-medium', statusColors[job.status])}>
                    {job.status}
                  </span>
                </div>
              </motion.div>
            ))
          )}
        </div>
      </motion.div>
    </div>
  );
}
