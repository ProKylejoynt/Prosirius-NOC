import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { ApiError, api, refreshAntiforgeryToken, resetAntiforgeryToken } from '../api/client';
import type { AuthStatus, Branding, Me } from '../api/types';

interface AuthState {
  status: AuthStatus | null;
  me: Me | null;
  branding: Branding;
  loading: boolean;
  can: (permission: string) => boolean;
  devSignIn: (key: string) => Promise<void>;
  localSignIn: (userName: string, password: string) => Promise<void>;
  changePassword: (currentPassword: string, newPassword: string) => Promise<void>;
  signOut: () => Promise<void>;
  reloadBranding: () => Promise<void>;
}

export const defaultBranding: Branding = {
  productName: 'Prosirius NOC',
  organisationName: 'Prosirius',
  primaryColour: '#0B4F8A',
  accentColour: '#F28C28',
};

const AuthContext = createContext<AuthState | null>(null);

function applyBranding(branding: Branding) {
  const root = document.documentElement;
  root.style.setProperty('--brand-primary', branding.primaryColour);
  root.style.setProperty('--brand-accent', branding.accentColour);
  document.title = branding.productName;
}

async function fetchAuth(): Promise<{ status: AuthStatus | null; me: Me | null }> {
  const status = await api.get<AuthStatus>('/api/auth/status');
  if (!status.isAuthenticated) return { status, me: null };
  try {
    return { status, me: await api.get<Me>('/api/auth/me') };
  } catch (error) {
    if (error instanceof ApiError && error.status === 401) return { status, me: null };
    throw error;
  }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthStatus | null>(null);
  const [me, setMe] = useState<Me | null>(null);
  const [branding, setBranding] = useState<Branding>(defaultBranding);
  const [loading, setLoading] = useState(true);

  const reloadBranding = useCallback(async () => {
    try {
      const b = await api.get<Branding>('/api/branding');
      setBranding(b);
      applyBranding(b);
    } catch {
      applyBranding(defaultBranding);
    }
  }, []);

  const load = useCallback(async () => {
    const result = await fetchAuth();
    setStatus(result.status);
    setMe(result.me);
    setLoading(false);
  }, []);

  useEffect(() => {
    // Initial load: state is only updated from promise callbacks, never synchronously in the effect body.
    let cancelled = false;
    api.get<Branding>('/api/branding').then(
      (b) => {
        if (cancelled) return;
        setBranding(b);
        applyBranding(b);
      },
      () => applyBranding(defaultBranding),
    );
    fetchAuth().then(
      (result) => {
        if (cancelled) return;
        setStatus(result.status);
        setMe(result.me);
        setLoading(false);
      },
      () => {
        if (!cancelled) setLoading(false);
      },
    );
    return () => {
      cancelled = true;
    };
  }, []);

  const devSignIn = useCallback(
    async (key: string) => {
      await refreshAntiforgeryToken();
      await api.post('/api/auth/dev-login', { key });
      resetAntiforgeryToken();
      await load();
    },
    [load],
  );

  const localSignIn = useCallback(
    async (userName: string, password: string) => {
      await refreshAntiforgeryToken();
      await api.post('/api/auth/local-login', { userName, password });
      resetAntiforgeryToken();
      await load();
    },
    [load],
  );

  const changePassword = useCallback(
    async (currentPassword: string, newPassword: string) => {
      await api.post('/api/auth/change-password', { currentPassword, newPassword });
      resetAntiforgeryToken();
      await load();
    },
    [load],
  );

  const signOut = useCallback(async () => {
    await api.post('/api/auth/logout');
    resetAntiforgeryToken();
    await load();
  }, [load]);

  const value = useMemo<AuthState>(
    () => ({
      status,
      me,
      branding,
      loading,
      can: (permission: string) => me?.permissions.includes(permission) ?? false,
      devSignIn,
      localSignIn,
      changePassword,
      signOut,
      reloadBranding,
    }),
    [status, me, branding, loading, devSignIn, localSignIn, changePassword, signOut, reloadBranding],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthState {
  const context = useContext(AuthContext);
  if (!context) throw new Error('useAuth must be used inside AuthProvider');
  return context;
}
