import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import type { Availability } from '../api/types';

/** Severity/health cue that never relies on colour alone: icon glyph + text label + colour. */
export function StatusBadge({ state, label }: { state: string; label?: string }) {
  const normalised = state.toLowerCase();
  const tone =
    normalised === 'healthy' || normalised === 'online' || normalised === 'available' || normalised === 'success'
      ? 'ok'
      : normalised === 'critical' ||
          normalised === 'offline' ||
          normalised === 'disconnected' ||
          normalised === 'failure'
        ? 'critical'
        : normalised === 'warning' || normalised === 'degraded' || normalised === 'denied'
          ? 'warning'
          : 'neutral';
  const glyph = tone === 'ok' ? '✓' : tone === 'critical' ? '✕' : tone === 'warning' ? '!' : '–';
  return (
    <span className={`badge badge-${tone}`}>
      <span aria-hidden="true">{glyph}</span> {label ?? humanise(state)}
    </span>
  );
}

export function humanise(value: string): string {
  return value.replace(/([a-z])([A-Z])/g, '$1 $2');
}

/** Explains why a figure is absent. Shown instead of zeros so nothing is fabricated. */
export function UnavailableNotice({ availability }: { availability: Availability }) {
  return (
    <div className="unavailable" role="status">
      <StatusBadge
        state={availability.state}
        label={availability.state === 'NotConfigured' ? 'Not configured' : 'Unavailable'}
      />
      <p>{availability.reason}</p>
    </div>
  );
}

export function ErrorMessage({ error }: { error: unknown }) {
  if (!error) return null;
  const text = error instanceof ApiError ? error.describe() : 'Something went wrong. Please try again.';
  return (
    <div className="error" role="alert">
      {text}
    </div>
  );
}

export function PageHeader({ title, children }: { title: string; children?: ReactNode }) {
  return (
    <div className="page-header">
      <h1>{title}</h1>
      <div className="page-actions">{children}</div>
    </div>
  );
}

export function Loading() {
  return (
    <p className="muted" role="status">
      Loading…
    </p>
  );
}

/** Small data-loading hook with explicit loading/error state. */
export function useLoad<T>(
  loader: () => Promise<T>,
  deps: unknown[],
): {
  data: T | null;
  error: unknown;
  loading: boolean;
  reload: () => void;
} {
  const [tick, setTick] = useState(0);
  const key = JSON.stringify([...deps, tick]);
  // Loading is derived: the latest settled result belongs to an older key while a request is in flight.
  const [result, setResult] = useState<{ key: string | null; data: T | null; error: unknown }>({
    key: null,
    data: null,
    error: null,
  });

  useEffect(() => {
    let cancelled = false;
    loader().then(
      (value) => {
        if (!cancelled) setResult({ key, data: value, error: null });
      },
      (e: unknown) => {
        if (!cancelled) setResult((r) => ({ key, data: r.data, error: e }));
      },
    );
    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key]);

  const reload = useCallback(() => setTick((t) => t + 1), []);
  return { data: result.data, error: result.error, loading: result.key !== key, reload };
}

export function Field({
  label,
  name,
  value,
  onChange,
  required,
  maxLength,
  type = 'text',
  autoComplete,
}: {
  label: string;
  name: string;
  value: string;
  onChange: (value: string) => void;
  required?: boolean;
  maxLength?: number;
  type?: string;
  autoComplete?: string;
}) {
  return (
    <label className="field">
      <span>
        {label}
        {required ? ' *' : ''}
      </span>
      <input
        name={name}
        type={type}
        value={value}
        required={required}
        maxLength={maxLength}
        autoComplete={autoComplete}
        onChange={(e) => onChange(e.target.value)}
      />
    </label>
  );
}

export function formatUtc(value: string | null): string {
  if (!value) return '—';
  return new Date(value).toLocaleString('en-ZA', { hour12: false });
}

export function formatBytes(value: number | null): string {
  if (value === null) return '—';
  const units = ['B', 'KB', 'MB', 'GB', 'TB'];
  let v = value;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return `${v.toFixed(i === 0 ? 0 : 1)} ${units[i]}`;
}
