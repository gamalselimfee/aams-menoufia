// عميل الاتصال بالواجهة البرمجية
const TOKEN_KEY = 'aams.token';

export const tokenStore = {
  get() { try { return sessionStorage.getItem(TOKEN_KEY) || localStorage.getItem(TOKEN_KEY); } catch { return null; } },
  set(t, remember) {
    try {
      sessionStorage.removeItem(TOKEN_KEY); localStorage.removeItem(TOKEN_KEY);
      if (t) (remember ? localStorage : sessionStorage).setItem(TOKEN_KEY, t);
    } catch { /* التخزين غير متاح */ }
  },
  remembered() { try { return !!localStorage.getItem(TOKEN_KEY); } catch { return false; } }
};

let onUnauthorized = () => {};
export function setUnauthorizedHandler(fn) { onUnauthorized = fn; }

export class ApiError extends Error {
  constructor(status, message) { super(message); this.status = status; }
}

function qs(params) {
  if (!params) return '';
  const u = new URLSearchParams();
  Object.entries(params).forEach(([k, v]) => { if (v !== undefined && v !== null && v !== '') u.append(k, v); });
  const s = u.toString();
  return s ? `?${s}` : '';
}

export async function api(path, { method = 'GET', body, params, raw } = {}) {
  const headers = {};
  const token = tokenStore.get();
  if (token) headers.Authorization = `Bearer ${token}`;
  let payload = body;
  if (body !== undefined && !(body instanceof FormData)) { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body); }
  let res;
  try {
    res = await fetch(`/api${path}${qs(params)}`, { method, headers, body: payload });
  } catch {
    throw new ApiError(0, 'تعذر الاتصال بالخادم. تحقق من الشبكة ثم حاول مرة أخرى.');
  }
  if (res.status === 401 && path !== '/auth/login') { onUnauthorized(); throw new ApiError(401, 'انتهت الجلسة. يرجى تسجيل الدخول مرة أخرى.'); }
  if (raw) { if (!res.ok) throw new ApiError(res.status, 'تعذر تنزيل الملف'); return res; }
  const text = await res.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = null; }
  if (!res.ok) {
    const msg = data?.message || (res.status === 429 ? 'محاولات كثيرة. انتظر دقيقة ثم حاول مرة أخرى.' : res.status === 403 ? 'ليست لديك صلاحية لتنفيذ هذا الإجراء' : 'حدث خطأ غير متوقع');
    throw new ApiError(res.status, msg);
  }
  return data;
}

export const get = (p, params) => api(p, { params });
export const post = (p, body) => api(p, { method: 'POST', body: body ?? {} });
export const put = (p, body) => api(p, { method: 'PUT', body: body ?? {} });
export const del = (p) => api(p, { method: 'DELETE' });

export async function uploadFile(file) {
  const fd = new FormData();
  fd.append('file', file);
  return api('/attachments', { method: 'POST', body: fd });
}

export async function downloadAttachment(id, fileName) {
  const res = await api(`/attachments/${id}`, { raw: true });
  const blob = await res.blob();
  saveBlob(blob, fileName);
}

export function saveBlob(blob, fileName) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url; a.download = fileName; document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1500);
}

export function downloadCsv(fileName, columns, rows) {
  const esc = (v) => `"${String(v ?? '').replace(/"/g, '""')}"`;
  const lines = [columns.map((c) => esc(c.label)).join(','), ...rows.map((r) => columns.map((c) => esc(r[c.key])).join(','))];
  saveBlob(new Blob(['﻿' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' }), fileName);
}
