const API_BASE = 'http://localhost:5001';

// Types
export interface Job {
  id: string;
  description: string;
  status: 'Pending' | 'Planning' | 'Running' | 'Paused' | 'Completed' | 'Failed' | 'Cancelled';
  createdAt: string;
  startedAt?: string;
  completedAt?: string;
  progress: number;
  stepCount: number;
  error?: { code: string; message: string };
}

export interface JobStep {
  id: string;
  name: string;
  pluginId: string;
  actionName: string;
}

export interface Plugin {
  id: string;
  name: string;
  state: string;
  isHealthy: boolean;
  lastHealthCheck?: string;
  lastError?: string;
}

export interface PluginDetail {
  id: string;
  name: string;
  version: string;
  description: string;
  author: string;
  actions: { name: string; description: string; risk: string }[];
}

export interface LogEntry {
  id: string;
  timestamp: string;
  eventType: string;
  severity: string;
  source: string;
  description: string;
  jobId?: string;
}

export interface DashboardStats {
  activeJobs: number;
  completedToday: number;
  budgetRemaining: number;
  activePlugins: number;
}

export interface BudgetStatus {
  asOf: string;
  budgets: { riskLevel: string; dailyLimit: number; used: number; remaining: number }[];
}

export interface HealthStatus {
  status: string;
  timestamp: string;
  version: string;
  uptimeSeconds: number;
  checks: { name: string; status: string; message?: string; error?: string }[];
  circuitBreakers: { serviceName: string; state: string; failureCount: number; lastFailure?: string }[];
}

export interface LlmSettings {
  hasOpenAiKey: boolean;
  hasAnthropicKey: boolean;
  defaultProvider: string;
}

// API Functions
async function fetchApi<T>(endpoint: string, options?: RequestInit): Promise<T> {
  const res = await fetch(`${API_BASE}${endpoint}`, {
    ...options,
    headers: {
      'Content-Type': 'application/json',
      ...options?.headers,
    },
  });
  if (!res.ok) {
    const error = await res.json().catch(() => ({ error: 'Unknown error' }));
    throw new Error(error.error || `HTTP ${res.status}`);
  }
  return res.json();
}

// Dashboard
export const api = {
  // Dashboard
  getDashboardStats: () => fetchApi<DashboardStats>('/api/dashboard/stats'),
  getRecentJobs: (count = 10) => fetchApi<{ id: string; title: string; status: string; time: string }[]>(`/api/jobs/recent?count=${count}`),

  // Jobs
  getJobs: (limit = 50, status?: string) => {
    const params = new URLSearchParams({ limit: String(limit) });
    if (status) params.set('status', status);
    return fetchApi<{ items: Job[]; totalCount: number }>(`/api/jobs?${params}`);
  },
  getJob: (id: string) => fetchApi<Job>(`/api/jobs/${id}`),
  createJob: (description: string) => fetchApi<{ jobId: string }>('/api/goals', {
    method: 'POST',
    body: JSON.stringify({ description }),
  }),
  cancelJob: (id: string) => fetchApi<void>(`/api/jobs/${id}/cancel`, { method: 'POST' }),
  retryJob: (id: string) => fetchApi<void>(`/api/jobs/${id}/retry`, { method: 'POST' }),

  // Plugins
  getPlugins: () => fetchApi<{ items: Plugin[]; totalCount: number }>('/api/plugins'),
  getPlugin: (id: string) => fetchApi<PluginDetail>(`/api/plugins/${id}`),

  // Logs
  getLogs: (limit = 100, level?: string) => {
    const params = new URLSearchParams({ limit: String(limit) });
    if (level) params.set('level', level);
    return fetchApi<{ items: LogEntry[]; totalCount: number }>(`/api/logs?${params}`);
  },

  // Safety Budget
  getBudget: () => fetchApi<BudgetStatus>('/api/safety/budget'),

  // Health
  getHealth: () => fetchApi<HealthStatus>('/api/health/detailed'),

  // Settings
  getLlmSettings: () => fetchApi<LlmSettings>('/api/settings/llm'),
  setOpenAiKey: (apiKey: string) => fetchApi<void>('/api/settings/llm/openai', {
    method: 'POST',
    body: JSON.stringify({ apiKey }),
  }),
  setAnthropicKey: (apiKey: string) => fetchApi<void>('/api/settings/llm/anthropic', {
    method: 'POST',
    body: JSON.stringify({ apiKey }),
  }),
};
