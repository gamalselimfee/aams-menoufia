import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { get, post, tokenStore, setUnauthorizedHandler } from './api';

const AuthCtx = createContext(null);

export function AuthProvider({ children }) {
  const [session, setSession] = useState(null);
  const [ready, setReady] = useState(false);

  const apply = useCallback((s, remember) => {
    if (s?.token) tokenStore.set(s.token, remember ?? tokenStore.remembered());
    setSession(s);
  }, []);

  const logout = useCallback(async (silent) => {
    if (!silent) { try { await post('/auth/logout'); } catch { /* تجاهل */ } }
    tokenStore.set(null);
    setSession(null);
  }, []);

  useEffect(() => {
    setUnauthorizedHandler(() => { tokenStore.set(null); setSession(null); });
    if (!tokenStore.get()) { setReady(true); return; }
    get('/auth/me').then((s) => setSession(s)).catch(() => tokenStore.set(null)).finally(() => setReady(true));
  }, []);

  const value = useMemo(() => ({
    session, ready,
    user: session?.user,
    role: session?.activeRole,
    roles: session?.roles || [],
    login: async (email, password, remember) => { const s = await post('/auth/login', { email, password }); apply(s, remember); return s; },
    switchRole: async (role) => { const s = await post('/auth/switch-role', { role }); apply(s); return s; },
    changePassword: async (currentPassword, newPassword) => { const s = await post('/auth/change-password', { currentPassword, newPassword }); apply(s); return s; },
    refresh: async () => { const s = await get('/auth/me'); setSession((old) => ({ ...s, token: old?.token })); },
    logout,
    /** مستوى الصلاحية 0/1/2 */
    level: (perm) => session?.permissions?.[perm] ?? 0,
    can: (perm, min = 1) => (session?.permissions?.[perm] ?? 0) >= min
  }), [session, ready, apply, logout]);

  return <AuthCtx.Provider value={value}>{children}</AuthCtx.Provider>;
}

export const useAuth = () => useContext(AuthCtx);

/** نطاق المستخدم الحالي حسب الدور */
export function scopeKind(role) {
  if (['ADM', 'UAU', 'UAM'].includes(role)) return 'uni';
  if (['FAU', 'FAM'].includes(role)) return 'fac';
  if (['DCO', 'HOD'].includes(role)) return 'dept';
  if (role === 'ADV') return 'adv';
  return 'none';
}
