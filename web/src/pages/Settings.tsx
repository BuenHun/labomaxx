import { useEffect, useState } from 'react';
import { motion } from 'framer-motion';
import {
  Settings as SettingsIcon,
  Key,
  CheckCircle2,
  XCircle,
  Loader2,
  Eye,
  EyeOff,
  Save,
  RefreshCw,
  Shield,
  Brain,
  Activity,
  Server,
} from 'lucide-react';
import { api, LlmSettings, HealthStatus, BudgetStatus } from '../lib/api';
import { cn } from '../lib/utils';

export function Settings() {
  const [llmSettings, setLlmSettings] = useState<LlmSettings | null>(null);
  const [health, setHealth] = useState<HealthStatus | null>(null);
  const [budget, setBudget] = useState<BudgetStatus | null>(null);
  const [loading, setLoading] = useState(true);

  // API Key states
  const [openaiKey, setOpenaiKey] = useState('');
  const [anthropicKey, setAnthropicKey] = useState('');
  const [showOpenaiKey, setShowOpenaiKey] = useState(false);
  const [showAnthropicKey, setShowAnthropicKey] = useState(false);
  const [savingOpenai, setSavingOpenai] = useState(false);
  const [savingAnthropic, setSavingAnthropic] = useState(false);
  const [saveStatus, setSaveStatus] = useState<{ type: 'success' | 'error'; message: string } | null>(null);

  const fetchData = async () => {
    try {
      const [llmData, healthData, budgetData] = await Promise.all([
        api.getLlmSettings(),
        api.getHealth(),
        api.getBudget(),
      ]);
      setLlmSettings(llmData);
      setHealth(healthData);
      setBudget(budgetData);
    } catch (error) {
      console.error('Failed to fetch settings:', error);
    } finally {
      setLoading(false);
    }
  };

  useEffect(() => {
    fetchData();
  }, []);

  const handleSaveOpenaiKey = async () => {
    if (!openaiKey.trim()) return;
    setSavingOpenai(true);
    setSaveStatus(null);
    try {
      await api.setOpenAiKey(openaiKey);
      setOpenaiKey('');
      setSaveStatus({ type: 'success', message: 'OpenAI API key saved successfully!' });
      fetchData();
    } catch (error) {
      setSaveStatus({ type: 'error', message: 'Failed to save OpenAI API key' });
    } finally {
      setSavingOpenai(false);
    }
  };

  const handleSaveAnthropicKey = async () => {
    if (!anthropicKey.trim()) return;
    setSavingAnthropic(true);
    setSaveStatus(null);
    try {
      await api.setAnthropicKey(anthropicKey);
      setAnthropicKey('');
      setSaveStatus({ type: 'success', message: 'Anthropic API key saved successfully!' });
      fetchData();
    } catch (error) {
      setSaveStatus({ type: 'error', message: 'Failed to save Anthropic API key' });
    } finally {
      setSavingAnthropic(false);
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
    <div className="space-y-8">
      {/* Header */}
      <div>
        <h2 className="text-2xl font-bold text-foreground">Settings</h2>
        <p className="text-muted-foreground">Configure your LaboMax instance</p>
      </div>

      {/* Status Message */}
      {saveStatus && (
        <motion.div
          initial={{ opacity: 0, y: -10 }}
          animate={{ opacity: 1, y: 0 }}
          className={cn(
            'flex items-center gap-2 rounded-xl px-4 py-3',
            saveStatus.type === 'success' ? 'bg-green-500/10 text-green-500' : 'bg-red-500/10 text-red-500'
          )}
        >
          {saveStatus.type === 'success' ? <CheckCircle2 className="h-5 w-5" /> : <XCircle className="h-5 w-5" />}
          {saveStatus.message}
        </motion.div>
      )}

      {/* LLM Configuration */}
      <motion.div
        initial={{ opacity: 0, y: 20 }}
        animate={{ opacity: 1, y: 0 }}
        className="rounded-2xl border border-border bg-card p-6 shadow-lg"
      >
        <div className="flex items-center gap-3 mb-6">
          <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-primary/10 text-primary">
            <Brain className="h-5 w-5" />
          </div>
          <div>
            <h3 className="text-lg font-semibold text-foreground">LLM Configuration</h3>
            <p className="text-sm text-muted-foreground">Configure AI providers for the autonomous agent</p>
          </div>
        </div>

        <div className="space-y-6">
          {/* Default Provider */}
          <div className="flex items-center justify-between rounded-xl border border-border bg-muted/50 p-4">
            <div>
              <label className="text-sm font-medium text-foreground">Default Provider</label>
              <p className="text-sm text-muted-foreground">Currently active LLM provider</p>
            </div>
            <span className="rounded-full bg-primary/10 px-4 py-2 text-sm font-medium text-primary">
              {llmSettings?.defaultProvider || 'Not configured'}
            </span>
          </div>

          {/* OpenAI API Key */}
          <div className="rounded-xl border border-border p-4">
            <div className="flex items-center justify-between mb-4">
              <div className="flex items-center gap-3">
                <Key className="h-5 w-5 text-muted-foreground" />
                <div>
                  <label className="text-sm font-medium text-foreground">OpenAI API Key</label>
                  <p className="text-sm text-muted-foreground">For GPT-4 and other OpenAI models</p>
                </div>
              </div>
              {llmSettings?.hasOpenAiKey ? (
                <span className="flex items-center gap-1 text-sm text-green-500">
                  <CheckCircle2 className="h-4 w-4" />
                  Configured
                </span>
              ) : (
                <span className="flex items-center gap-1 text-sm text-muted-foreground">
                  <XCircle className="h-4 w-4" />
                  Not set
                </span>
              )}
            </div>
            <div className="flex gap-3">
              <div className="relative flex-1">
                <input
                  type={showOpenaiKey ? 'text' : 'password'}
                  value={openaiKey}
                  onChange={(e) => setOpenaiKey(e.target.value)}
                  placeholder="sk-..."
                  className="w-full rounded-lg border border-input bg-background px-4 py-2 pr-10 text-foreground placeholder:text-muted-foreground focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20"
                />
                <button
                  type="button"
                  onClick={() => setShowOpenaiKey(!showOpenaiKey)}
                  className="absolute right-3 top-1/2 -translate-y-1/2 text-muted-foreground hover:text-foreground"
                >
                  {showOpenaiKey ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
                </button>
              </div>
              <button
                onClick={handleSaveOpenaiKey}
                disabled={savingOpenai || !openaiKey.trim()}
                className="flex items-center gap-2 rounded-lg bg-primary px-4 py-2 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-50"
              >
                {savingOpenai ? <Loader2 className="h-4 w-4 animate-spin" /> : <Save className="h-4 w-4" />}
                Save
              </button>
            </div>
          </div>

          {/* Anthropic API Key */}
          <div className="rounded-xl border border-border p-4">
            <div className="flex items-center justify-between mb-4">
              <div className="flex items-center gap-3">
                <Key className="h-5 w-5 text-muted-foreground" />
                <div>
                  <label className="text-sm font-medium text-foreground">Anthropic API Key</label>
                  <p className="text-sm text-muted-foreground">For Claude models</p>
                </div>
              </div>
              {llmSettings?.hasAnthropicKey ? (
                <span className="flex items-center gap-1 text-sm text-green-500">
                  <CheckCircle2 className="h-4 w-4" />
                  Configured
                </span>
              ) : (
                <span className="flex items-center gap-1 text-sm text-muted-foreground">
                  <XCircle className="h-4 w-4" />
                  Not set
                </span>
              )}
            </div>
            <div className="flex gap-3">
              <div className="relative flex-1">
                <input
                  type={showAnthropicKey ? 'text' : 'password'}
                  value={anthropicKey}
                  onChange={(e) => setAnthropicKey(e.target.value)}
                  placeholder="sk-ant-..."
                  className="w-full rounded-lg border border-input bg-background px-4 py-2 pr-10 text-foreground placeholder:text-muted-foreground focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20"
                />
                <button
                  type="button"
                  onClick={() => setShowAnthropicKey(!showAnthropicKey)}
                  className="absolute right-3 top-1/2 -translate-y-1/2 text-muted-foreground hover:text-foreground"
                >
                  {showAnthropicKey ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
                </button>
              </div>
              <button
                onClick={handleSaveAnthropicKey}
                disabled={savingAnthropic || !anthropicKey.trim()}
                className="flex items-center gap-2 rounded-lg bg-primary px-4 py-2 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-50"
              >
                {savingAnthropic ? <Loader2 className="h-4 w-4 animate-spin" /> : <Save className="h-4 w-4" />}
                Save
              </button>
            </div>
          </div>
        </div>
      </motion.div>

      {/* Safety Budget */}
      <motion.div
        initial={{ opacity: 0, y: 20 }}
        animate={{ opacity: 1, y: 0 }}
        transition={{ delay: 0.1 }}
        className="rounded-2xl border border-border bg-card p-6 shadow-lg"
      >
        <div className="flex items-center gap-3 mb-6">
          <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-yellow-500/10 text-yellow-500">
            <Shield className="h-5 w-5" />
          </div>
          <div>
            <h3 className="text-lg font-semibold text-foreground">Safety Budget</h3>
            <p className="text-sm text-muted-foreground">
              {budget ? `As of ${new Date(budget.asOf).toLocaleString()}` : 'Daily risk-level budgets'}
            </p>
          </div>
        </div>

        <div className="grid gap-4 md:grid-cols-2 lg:grid-cols-4">
          {budget?.budgets.map((b) => (
            <div
              key={b.riskLevel}
              className="rounded-xl border border-border bg-muted/50 p-4"
            >
              <div className="flex items-center justify-between mb-2">
                <span className="text-sm font-medium text-foreground">{b.riskLevel}</span>
                <span className={cn(
                  'text-xs font-medium',
                  b.remaining > b.dailyLimit * 0.5 ? 'text-green-500' :
                  b.remaining > b.dailyLimit * 0.2 ? 'text-yellow-500' : 'text-red-500'
                )}>
                  {Math.round((b.remaining / b.dailyLimit) * 100)}%
                </span>
              </div>
              <div className="h-2 w-full overflow-hidden rounded-full bg-muted">
                <div
                  className={cn(
                    'h-full transition-all',
                    b.remaining > b.dailyLimit * 0.5 ? 'bg-green-500' :
                    b.remaining > b.dailyLimit * 0.2 ? 'bg-yellow-500' : 'bg-red-500'
                  )}
                  style={{ width: `${(b.remaining / b.dailyLimit) * 100}%` }}
                />
              </div>
              <div className="mt-2 flex justify-between text-xs text-muted-foreground">
                <span>Used: {b.used}</span>
                <span>Limit: {b.dailyLimit}</span>
              </div>
            </div>
          ))}
        </div>
      </motion.div>

      {/* Health Status */}
      <motion.div
        initial={{ opacity: 0, y: 20 }}
        animate={{ opacity: 1, y: 0 }}
        transition={{ delay: 0.2 }}
        className="rounded-2xl border border-border bg-card p-6 shadow-lg"
      >
        <div className="flex items-center justify-between mb-6">
          <div className="flex items-center gap-3">
            <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-green-500/10 text-green-500">
              <Activity className="h-5 w-5" />
            </div>
            <div>
              <h3 className="text-lg font-semibold text-foreground">System Health</h3>
              <p className="text-sm text-muted-foreground">
                {health ? `v${health.version} · Uptime: ${Math.floor(health.uptimeSeconds / 3600)}h ${Math.floor((health.uptimeSeconds % 3600) / 60)}m` : 'System status'}
              </p>
            </div>
          </div>
          <button
            onClick={fetchData}
            className="flex items-center gap-2 rounded-lg border border-border bg-background px-3 py-2 text-sm text-foreground transition-colors hover:bg-accent"
          >
            <RefreshCw className="h-4 w-4" />
            Refresh
          </button>
        </div>

        {/* Health Checks */}
        <div className="space-y-4">
          <h4 className="text-sm font-medium text-muted-foreground">Health Checks</h4>
          <div className="grid gap-3 md:grid-cols-2">
            {health?.checks.map((check) => (
              <div
                key={check.name}
                className="flex items-center justify-between rounded-xl border border-border bg-muted/50 p-3"
              >
                <div className="flex items-center gap-3">
                  <Server className="h-4 w-4 text-muted-foreground" />
                  <span className="text-sm text-foreground">{check.name}</span>
                </div>
                {check.status === 'Healthy' ? (
                  <span className="flex items-center gap-1 text-xs text-green-500">
                    <CheckCircle2 className="h-3 w-3" />
                    Healthy
                  </span>
                ) : (
                  <span className="flex items-center gap-1 text-xs text-red-500">
                    <XCircle className="h-3 w-3" />
                    {check.status}
                  </span>
                )}
              </div>
            ))}
          </div>
        </div>

        {/* Circuit Breakers */}
        {health?.circuitBreakers && health.circuitBreakers.length > 0 && (
          <div className="mt-6 space-y-4">
            <h4 className="text-sm font-medium text-muted-foreground">Circuit Breakers</h4>
            <div className="grid gap-3 md:grid-cols-2">
              {health.circuitBreakers.map((cb) => (
                <div
                  key={cb.serviceName}
                  className={cn(
                    'rounded-xl border p-3',
                    cb.state === 'Closed' ? 'border-green-500/20 bg-green-500/5' :
                    cb.state === 'Open' ? 'border-red-500/20 bg-red-500/5' :
                    'border-yellow-500/20 bg-yellow-500/5'
                  )}
                >
                  <div className="flex items-center justify-between">
                    <span className="text-sm font-medium text-foreground">{cb.serviceName}</span>
                    <span className={cn(
                      'rounded-full px-2 py-0.5 text-xs font-medium',
                      cb.state === 'Closed' ? 'bg-green-500/10 text-green-500' :
                      cb.state === 'Open' ? 'bg-red-500/10 text-red-500' :
                      'bg-yellow-500/10 text-yellow-500'
                    )}>
                      {cb.state}
                    </span>
                  </div>
                  <div className="mt-2 text-xs text-muted-foreground">
                    Failures: {cb.failureCount}
                    {cb.lastFailure && ` · Last: ${new Date(cb.lastFailure).toLocaleString()}`}
                  </div>
                </div>
              ))}
            </div>
          </div>
        )}
      </motion.div>
    </div>
  );
}
