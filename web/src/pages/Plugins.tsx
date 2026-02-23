import { useEffect, useState } from 'react';
import { motion, AnimatePresence } from 'framer-motion';
import {
  Plug,
  CheckCircle2,
  XCircle,
  AlertTriangle,
  Loader2,
  RefreshCw,
  Eye,
  Power,
  Shield,
  Zap,
} from 'lucide-react';
import { api, Plugin, PluginDetail } from '../lib/api';
import { cn } from '../lib/utils';

const stateColors: Record<string, string> = {
  Active: 'bg-green-500/10 text-green-500 border-green-500/20',
  Inactive: 'bg-gray-500/10 text-gray-500 border-gray-500/20',
  Error: 'bg-red-500/10 text-red-500 border-red-500/20',
  Loading: 'bg-blue-500/10 text-blue-500 border-blue-500/20',
};

const riskColors: Record<string, string> = {
  Low: 'bg-green-500/10 text-green-500',
  Medium: 'bg-yellow-500/10 text-yellow-500',
  High: 'bg-orange-500/10 text-orange-500',
  Critical: 'bg-red-500/10 text-red-500',
};

export function Plugins() {
  const [plugins, setPlugins] = useState<Plugin[]>([]);
  const [loading, setLoading] = useState(true);
  const [selectedPlugin, setSelectedPlugin] = useState<PluginDetail | null>(null);
  const [loadingDetail, setLoadingDetail] = useState(false);

  const fetchPlugins = async () => {
    try {
      const data = await api.getPlugins();
      setPlugins(data.items);
    } catch (error) {
      console.error('Failed to fetch plugins:', error);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchPlugins();
    const interval = setInterval(fetchPlugins, 10000);
    return () => clearInterval(interval);
  }, []);

  const handleViewDetail = async (id: string) => {
    setLoadingDetail(true);
    try {
      const detail = await api.getPlugin(id);
      setSelectedPlugin(detail);
    } catch (error) {
      console.error('Failed to fetch plugin detail:', error);
    } finally {
      setLoadingDetail(false);
    }
  };

  if (loading) {
    return (
      <div className="flex h-[60vh] items-center justify-center">
        <Loader2 className="h-8 w-8 animate-spin text-primary" />
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Header */}
      <div className="flex items-center justify-between">
        <div>
          <h2 className="text-2xl font-bold text-foreground">Plugins</h2>
          <p className="text-muted-foreground">Manage and monitor your automation plugins</p>
        </div>
        <button
          onClick={fetchPlugins}
          className="flex items-center gap-2 rounded-lg border border-border bg-card px-4 py-2 text-sm font-medium text-foreground transition-colors hover:bg-accent"
        >
          <RefreshCw className="h-4 w-4" />
          Refresh
        </button>
      </div>

      {/* Plugin Grid */}
      <div className="grid gap-6 md:grid-cols-2 lg:grid-cols-3">
        {plugins.length === 0 ? (
          <div className="col-span-full flex flex-col items-center justify-center rounded-2xl border border-border bg-card py-12">
            <Plug className="mb-2 h-12 w-12 text-muted-foreground" />
            <p className="text-lg font-medium text-foreground">No plugins found</p>
            <p className="text-muted-foreground">Plugins will appear here when loaded</p>
          </div>
        ) : (
          plugins.map((plugin, index) => (
            <motion.div
              key={plugin.id}
              initial={{ opacity: 0, y: 20 }}
              animate={{ opacity: 1, y: 0 }}
              transition={{ delay: index * 0.05 }}
              className="group relative overflow-hidden rounded-2xl border border-border bg-card p-6 shadow-lg transition-all hover:shadow-xl"
            >
              {/* Health indicator */}
              <div className="absolute right-4 top-4">
                {plugin.isHealthy ? (
                  <div className="flex items-center gap-1 rounded-full bg-green-500/10 px-2 py-1 text-xs text-green-500">
                    <CheckCircle2 className="h-3 w-3" />
                    Healthy
                  </div>
                ) : (
                  <div className="flex items-center gap-1 rounded-full bg-red-500/10 px-2 py-1 text-xs text-red-500">
                    <XCircle className="h-3 w-3" />
                    Unhealthy
                  </div>
                )}
              </div>

              {/* Plugin icon */}
              <div className="mb-4 flex h-14 w-14 items-center justify-center rounded-2xl bg-primary/10 text-primary">
                <Plug className="h-7 w-7" />
              </div>

              {/* Plugin info */}
              <h3 className="text-lg font-semibold text-foreground">{plugin.name}</h3>
              <p className="mt-1 text-sm text-muted-foreground">{plugin.id}</p>

              {/* State badge */}
              <div className="mt-4 flex items-center gap-2">
                <span className={cn('inline-flex items-center gap-1 rounded-full border px-3 py-1 text-xs font-medium', stateColors[plugin.state] || stateColors.Inactive)}>
                  <Power className="h-3 w-3" />
                  {plugin.state}
                </span>
              </div>

              {/* Last health check */}
              {plugin.lastHealthCheck && (
                <p className="mt-3 text-xs text-muted-foreground">
                  Last check: {new Date(plugin.lastHealthCheck).toLocaleString()}
                </p>
              )}

              {/* Error message */}
              {plugin.lastError && (
                <div className="mt-3 flex items-start gap-2 rounded-lg bg-destructive/10 p-2 text-xs text-destructive">
                  <AlertTriangle className="h-3 w-3 mt-0.5 flex-shrink-0" />
                  <span className="line-clamp-2">{plugin.lastError}</span>
                </div>
              )}

              {/* Actions */}
              <div className="mt-4 flex gap-2">
                <button
                  onClick={() => handleViewDetail(plugin.id)}
                  className="flex flex-1 items-center justify-center gap-2 rounded-lg border border-border bg-background px-3 py-2 text-sm font-medium text-foreground transition-colors hover:bg-accent"
                >
                  <Eye className="h-4 w-4" />
                  View Details
                </button>
              </div>
            </motion.div>
          ))
        )}
      </div>

      {/* Plugin Detail Modal */}
      <AnimatePresence>
        {selectedPlugin && (
          <motion.div
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            className="fixed inset-0 z-50 flex items-center justify-center bg-black/50 backdrop-blur-sm"
            onClick={() => setSelectedPlugin(null)}
          >
            <motion.div
              initial={{ scale: 0.9, y: 20 }}
              animate={{ scale: 1, y: 0 }}
              exit={{ scale: 0.9, y: 20 }}
              className="m-4 max-h-[80vh] w-full max-w-2xl overflow-auto rounded-2xl border border-border bg-card p-6 shadow-2xl"
              onClick={(e) => e.stopPropagation()}
            >
              <div className="flex items-start justify-between">
                <div className="flex items-center gap-4">
                  <div className="flex h-14 w-14 items-center justify-center rounded-2xl bg-primary/10 text-primary">
                    <Plug className="h-7 w-7" />
                  </div>
                  <div>
                    <h3 className="text-xl font-semibold text-foreground">{selectedPlugin.name}</h3>
                    <p className="text-sm text-muted-foreground">v{selectedPlugin.version}</p>
                  </div>
                </div>
                <button
                  onClick={() => setSelectedPlugin(null)}
                  className="rounded-lg p-2 text-muted-foreground transition-colors hover:bg-muted"
                >
                  <XCircle className="h-5 w-5" />
                </button>
              </div>

              <div className="mt-6 space-y-6">
                {/* Description */}
                <div>
                  <label className="text-sm font-medium text-muted-foreground">Description</label>
                  <p className="mt-1 text-foreground">{selectedPlugin.description}</p>
                </div>

                {/* Metadata */}
                <div className="grid grid-cols-2 gap-4">
                  <div>
                    <label className="text-sm font-medium text-muted-foreground">Author</label>
                    <p className="mt-1 text-foreground">{selectedPlugin.author}</p>
                  </div>
                  <div>
                    <label className="text-sm font-medium text-muted-foreground">Plugin ID</label>
                    <p className="mt-1 font-mono text-sm text-foreground">{selectedPlugin.id}</p>
                  </div>
                </div>

                {/* Actions */}
                <div>
                  <label className="text-sm font-medium text-muted-foreground">Available Actions</label>
                  <div className="mt-3 space-y-3">
                    {selectedPlugin.actions.map((action) => (
                      <div
                        key={action.name}
                        className="rounded-xl border border-border bg-muted/50 p-4"
                      >
                        <div className="flex items-center justify-between">
                          <div className="flex items-center gap-2">
                            <Zap className="h-4 w-4 text-primary" />
                            <span className="font-medium text-foreground">{action.name}</span>
                          </div>
                          <span className={cn('inline-flex items-center gap-1 rounded-full px-2 py-1 text-xs font-medium', riskColors[action.risk] || riskColors.Low)}>
                            <Shield className="h-3 w-3" />
                            {action.risk}
                          </span>
                        </div>
                        <p className="mt-2 text-sm text-muted-foreground">{action.description}</p>
                      </div>
                    ))}
                  </div>
                </div>
              </div>
            </motion.div>
          </motion.div>
        )}
      </AnimatePresence>

      {/* Loading overlay for detail */}
      {loadingDetail && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/30 backdrop-blur-sm">
          <Loader2 className="h-8 w-8 animate-spin text-primary" />
        </div>
      )}
    </div>
  );
}
