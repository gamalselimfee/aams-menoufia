import { createContext, useCallback, useContext, useEffect, useRef, useState } from 'react';
import { get } from '../api';
import { initials, nf } from '../labels';

/* ---------------- أيقونات ---------------- */
const P = {
  dash: '<rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/>',
  users: '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75"/>',
  shield: '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><path d="m9 12 2 2 4-4"/>',
  building: '<rect x="4" y="2" width="16" height="20" rx="2"/><path d="M9 22v-4h6v4M8 6h.01M12 6h.01M16 6h.01M8 10h.01M12 10h.01M16 10h.01M8 14h.01M12 14h.01M16 14h.01"/>',
  cap: '<path d="M22 10 12 5 2 10l10 5 10-5z"/><path d="M6 12v5c3 3 9 3 12 0v-5"/>',
  shuffle: '<path d="M16 3h5v5M4 20 21 3M21 16v5h-5M15 15l6 6M4 4l5 5"/>',
  layers: '<path d="m12 2 10 5-10 5L2 7l10-5z"/><path d="m2 17 10 5 10-5M2 12l10 5 10-5"/>',
  target: '<circle cx="12" cy="12" r="10"/><circle cx="12" cy="12" r="6"/><circle cx="12" cy="12" r="2"/>',
  file: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><path d="M14 2v6h6M16 13H8M16 17H8M10 9H8"/>',
  mail: '<rect x="2" y="4" width="20" height="16" rx="2"/><path d="m22 7-10 6L2 7"/>',
  cal: '<rect x="3" y="4" width="18" height="18" rx="2"/><path d="M16 2v4M8 2v4M3 10h18"/>',
  chart: '<path d="M3 3v18h18"/><path d="M18 17V9M13 17V5M8 17v-3"/>',
  list: '<path d="M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01"/>',
  bell: '<path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/>',
  menu: '<path d="M3 12h18M3 6h18M3 18h18"/>',
  logout: '<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4M16 17l5-5-5-5M21 12H9"/>',
  moon: '<path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9z"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  book: '<path d="M4 19.5A2.5 2.5 0 0 1 6.5 17H20V2H6.5A2.5 2.5 0 0 0 4 4.5v15z"/>',
  clip: '<path d="m21.44 11.05-9.19 9.19a6 6 0 0 1-8.49-8.49l9.19-9.19a4 4 0 0 1 5.66 5.66l-9.2 9.19a2 2 0 0 1-2.83-2.83l8.49-8.48"/>',
  dl: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4M7 10l5 5 5-5M12 15V3"/>',
  user: '<circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/>',
  x: '<path d="M18 6 6 18M6 6l12 12"/>',
  send: '<path d="m22 2-7 20-4-9-9-4z"/><path d="M22 2 11 13"/>',
  check: '<path d="M20 6 9 17l-5-5"/>',
  upload: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4M17 8l-5-5-5 5M12 3v12"/>'
};
export function Icon({ name, size }) {
  return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"
    style={size ? { width: size, height: size } : undefined} dangerouslySetInnerHTML={{ __html: P[name] || '' }} />;
}

/* ---------------- رسائل التنبيه ---------------- */
const ToastCtx = createContext(() => {});
export function ToastProvider({ children }) {
  const [items, setItems] = useState([]);
  const push = useCallback((text) => {
    const id = Math.random();
    setItems((x) => [...x, { id, text }]);
    setTimeout(() => setItems((x) => x.filter((i) => i.id !== id)), 3500);
  }, []);
  return <ToastCtx.Provider value={push}>{children}
    <div className="toasts" aria-live="polite">{items.map((t) => <div className="toast" key={t.id}>{t.text}</div>)}</div>
  </ToastCtx.Provider>;
}
export const useToast = () => useContext(ToastCtx);

/* ---------------- جلب البيانات ---------------- */
export function useApi(path, params, deps = []) {
  const [state, setState] = useState({ data: null, loading: true, error: null });
  const key = JSON.stringify([path, params]);
  const seq = useRef(0);
  const load = useCallback(async () => {
    if (!path) { setState({ data: null, loading: false, error: null }); return; }
    const n = ++seq.current;
    setState((s) => ({ ...s, loading: true, error: null }));
    try { const data = await get(path, params); if (n === seq.current) setState({ data, loading: false, error: null }); }
    catch (e) { if (n === seq.current) setState({ data: null, loading: false, error: e.message }); }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, ...deps]);
  useEffect(() => { load(); }, [load]);
  return { ...state, reload: load };
}

/** تنفيذ إجراء مع رسالة نجاح/خطأ */
export function useAction() {
  const toast = useToast();
  const [busy, setBusy] = useState(false);
  const run = useCallback(async (fn, success) => {
    setBusy(true);
    try { const r = await fn(); if (success) toast(success); return r ?? true; }
    catch (e) { toast(e.message); return null; }
    finally { setBusy(false); }
  }, [toast]);
  return [run, busy];
}

export function useDebounced(value, ms = 300) {
  const [v, setV] = useState(value);
  useEffect(() => { const t = setTimeout(() => setV(value), ms); return () => clearTimeout(t); }, [value, ms]);
  return v;
}

/* ---------------- مكونات العرض ---------------- */
export const Spinner = ({ text = 'جارٍ التحميل…' }) => <div className="spinner">{text}</div>;
export const ErrorBox = ({ error, onRetry }) => error ? <div className="err">{error} {onRetry && <button className="inline-link" onClick={onRetry}>إعادة المحاولة</button>}</div> : null;
export const Empty = ({ children = 'لا توجد بيانات' }) => <div className="empty">{children}</div>;

export function Loader({ q, children }) {
  if (q.data == null) {
    if (q.error) return <ErrorBox error={q.error} onRetry={q.reload} />;
    return q.loading ? <Spinner /> : null;
  }
  return children(q.data);
}

export const Pill = ({ tone = '', children }) => <span className={`pill ${tone}`}>{children}</span>;
export const Tag = ({ acc, children }) => <span className={`tag ${acc ? 'acc' : ''}`}>{children}</span>;
export const Avatar = ({ name, size }) => <span className="av" style={size ? { width: size, height: size, fontSize: size / 3 } : undefined}>{initials(name)}</span>;

export function Kpi({ label, value, sub, tone }) {
  return <div className={`kpi ${tone || ''}`}><span className="l">{label}</span><span className="v">{value}</span>{sub ? <span className="s">{sub}</span> : null}</div>;
}

export function Card({ title, actions, children, className = '' }) {
  return <section className={`card ${className}`}>
    {title || actions ? <div className="card-h">{title && <h3>{title}</h3>}<span className="sp" />{actions}</div> : null}
    {children}
  </section>;
}

export function SectionTitle({ title, sub, actions }) {
  return <div className="sec-title"><h2>{title}</h2><span style={{ flex: 1 }} />{actions}{sub && <p>{sub}</p>}</div>;
}

export function Tabs({ items, value, onChange }) {
  return <div className="tabs" role="tablist">
    {items.map(([k, l, c]) => <button key={k} role="tab" aria-selected={k === value} className={k === value ? 'on' : ''} onClick={() => onChange(k)}>
      {l}{c != null ? <span className="c">{nf(c)}</span> : null}</button>)}
  </div>;
}

export function Bars({ items, max, suffix = '', tone }) {
  const m = max || Math.max(1, ...items.map((i) => i.v));
  return <div className="bars">{items.map((i, n) => <div className="bar" key={n}>
    <span className="lb" title={i.l}>{i.l}</span>
    <div className="tr"><div className={`fl ${i.t || tone || ''}`} style={{ width: `${Math.max(1.5, Math.min(100, (i.v * 100) / m))}%` }} /></div>
    <span className="vv">{nf(i.v)}{suffix}</span></div>)}
  </div>;
}

export function Meter({ value, max, tone }) {
  const p = Math.min(100, max ? Math.round((value * 100) / max) : 0);
  const raw = max ? (value * 100) / max : 0;
  const t = tone || (raw > 100 ? 'bad' : raw >= 90 ? 'warn' : '');
  const color = t === 'bad' ? 'var(--bad)' : t === 'warn' ? 'var(--warn)' : t === 'ok' ? 'var(--ok)' : undefined;
  return <div className="meter" title={`${p}%`}><span style={{ width: `${p}%`, background: color }} /></div>;
}

export function MeterRow({ value, max, label, tone }) {
  return <div className="row" style={{ flexWrap: 'nowrap' }}><Meter value={value} max={max} tone={tone} /><span className="num small">{label}</span></div>;
}

/** جدول بسيط: columns = [{h, n(numeric), r: row => node}] */
export function Table({ columns, rows, empty = 'لا توجد بيانات', rowKey = (r, i) => r.id ?? i }) {
  if (!rows?.length) return <Empty>{empty}</Empty>;
  return <div className="tw"><table>
    <thead><tr>{columns.map((c, i) => <th key={i} className={c.n ? 'n' : ''}>{c.h}</th>)}</tr></thead>
    <tbody>{rows.map((r, i) => <tr key={rowKey(r, i)}>{columns.map((c, j) => <td key={j} className={c.n ? 'n' : c.cls || ''}>{c.r(r, i)}</td>)}</tr>)}</tbody>
  </table></div>;
}

export function Pager({ page, pageSize, total, onPage }) {
  const pages = Math.ceil((total || 0) / pageSize);
  if (pages <= 1) return null;
  return <div className="row" style={{ padding: '12px 16px', justifyContent: 'space-between' }}>
    <span className="muted small">عرض {nf((page - 1) * pageSize + 1)}–{nf(Math.min(total, page * pageSize))} من {nf(total)}</span>
    <div className="row">
      <button className="btn sm" disabled={page <= 1} onClick={() => onPage(page - 1)}>السابق</button>
      <button className="btn sm" disabled={page >= pages} onClick={() => onPage(page + 1)}>التالي</button>
    </div>
  </div>;
}

export function Modal({ title, onClose, children, footer, wide, head }) {
  useEffect(() => {
    const h = (e) => { if (e.key === 'Escape') onClose(); };
    document.addEventListener('keydown', h);
    return () => document.removeEventListener('keydown', h);
  }, [onClose]);
  return <div className="ov" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
    <div className={`modal ${wide ? 'wide' : ''}`} role="dialog" aria-modal="true" aria-label={title}>
      <div className="mh"><h3>{title}</h3>{head}<button className="iconbtn" onClick={onClose} aria-label="إغلاق"><Icon name="x" /></button></div>
      <div className="mb">{children}</div>
      {footer ? <div className="mf">{footer}</div> : null}
    </div>
  </div>;
}

export function Field({ label, hint, full, children }) {
  return <label className={`f ${full ? 'full' : ''}`}>{label}{hint ? <span className="h">{hint}</span> : null}{children}</label>;
}

export function Select({ value, onChange, options, placeholder, id, style, disabled }) {
  return <select className="inp" id={id} style={style} disabled={disabled} value={value ?? ''} onChange={(e) => onChange(e.target.value)}>
    {placeholder !== undefined && <option value="">{placeholder}</option>}
    {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
  </select>;
}

/** خطوات مسار الاعتماد */
export function Steps({ steps }) {
  return <div className="steps">{steps.map((s, i) => <div key={i} className={`st ${s.state || ''}`}>
    <span className="c">{s.state === 'done' ? '✓' : s.n ?? i + 1}</span><span>{s.label}</span></div>)}</div>;
}

export function Timeline({ items }) {
  if (!items?.length) return <Empty>لا يوجد سجل</Empty>;
  return <div className="timeline">{items.map((h, i) => <div key={i} className={`tl ${/إعادة|رفض/.test(h.action) ? 'bad' : /اعتماد|رفع|تطبيق/.test(h.action) ? 'ok' : ''}`}>
    <div><b>{h.action}</b>{h.actorName ? ` – ${h.actorName}` : ''}</div>
    {h.note ? <div className="small">{h.note}</div> : null}
    <div className="t">{new Date(h.createdAt).toLocaleString('ar-EG-u-nu-latn', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })}</div>
  </div>)}</div>;
}

export function Checks({ items, value, onChange, max }) {
  const set = new Set(value);
  return <div className="checks" style={{ maxHeight: max || 220, overflow: 'auto', border: '1px solid var(--line)', borderRadius: 8, padding: 10 }}>
    {items.length ? items.map((it) => <label key={it.value}><input type="checkbox" checked={set.has(it.value)}
      onChange={(e) => { const n = new Set(set); e.target.checked ? n.add(it.value) : n.delete(it.value); onChange([...n]); }} />{it.label}</label>)
      : <span className="muted">لا توجد عناصر</span>}
  </div>;
}

/** وظيفة مساعدة: ربط حقل نموذج بحالة */
export const bind = (state, setState, key) => ({ value: state[key] ?? '', onChange: (e) => setState((s) => ({ ...s, [key]: e.target.value })) });
