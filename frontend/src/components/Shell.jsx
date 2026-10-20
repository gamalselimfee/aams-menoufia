import { useCallback, useEffect, useRef, useState } from 'react';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import * as signalR from '@microsoft/signalr';
import { get, post, tokenStore } from '../api';
import { useAuth, scopeKind } from '../auth';
import { ROLE_NAMES, ago, nf } from '../labels';
import { Avatar, Icon, useToast } from './ui';

export const NAV = [
  ['الرئيسية', [['/', 'لوحة المعلومات', 'dash', (a) => a.can('dashboard')]]],
  ['الإرشاد الأكاديمي', [
    ['/my-students', 'طلابي والجلسات', 'book', (a) => a.role === 'ADV'],
    ['/advisors', 'المرشدون الأكاديميون', 'cap', (a) => a.can('advisors')],
    ['/distribution', 'الطلاب والتوزيع', 'shuffle', (a) => a.can('distribution') && a.role !== 'ADV'],
    ['/reports', 'التقارير', 'file', (a) => a.can('reports')]]],
  ['التواصل', [['/messages', 'المراسلات', 'mail', (a) => a.can('messages')], ['/meetings', 'الاجتماعات', 'cal', (a) => a.can('meetings')]]],
  ['الوحدات', [['/units', 'وحدة الإرشاد بالكلية', 'layers', (a) => a.can('units')], ['/central', 'الوحدة المركزية', 'target', (a) => a.can('central')]]],
  ['التحليل', [['/stats', 'التقارير الإحصائية', 'chart', (a) => a.can('stats')]]],
  ['إدارة النظام', [
    ['/users', 'المستخدمون', 'users', (a) => a.can('users', 2)],
    ['/permissions', 'الصلاحيات', 'shield', (a) => a.can('permissions', 2)],
    ['/structure', 'الكليات والأقسام', 'building', (a) => a.can('structure')],
    ['/audit', 'سجل التدقيق', 'list', (a) => a.can('audit')]]]
];

export const TITLES = {
  '/': 'لوحة المعلومات', '/my-students': 'طلابي والجلسات الإرشادية', '/advisors': 'المرشدون الأكاديميون', '/distribution': 'الطلاب وتوزيعهم على المرشدين',
  '/reports': 'التقارير', '/messages': 'المراسلات الداخلية', '/meetings': 'الاجتماعات', '/units': 'وحدة الإرشاد الأكاديمي بالكلية',
  '/central': 'الوحدة المركزية للإرشاد الأكاديمي', '/stats': 'التقارير الإحصائية', '/users': 'إدارة المستخدمين', '/permissions': 'مصفوفة الصلاحيات',
  '/structure': 'الكليات والأقسام والبرامج', '/audit': 'سجل التدقيق', '/notifications': 'الإشعارات', '/profile': 'حسابي'
};

function scopeLabel(user, role) {
  const k = scopeKind(role);
  if (k === 'uni') return 'جامعة المنوفية';
  if (k === 'fac') return user?.facultyName || '';
  return [user?.departmentName && `قسم ${user.departmentName}`, user?.facultyName].filter(Boolean).join(' – ');
}

function toggleTheme() {
  const r = document.documentElement;
  const dark = r.dataset.theme ? r.dataset.theme === 'dark' : matchMedia('(prefers-color-scheme: dark)').matches;
  r.dataset.theme = dark ? 'light' : 'dark';
  try { localStorage.setItem('aams.theme', r.dataset.theme); } catch { /* */ }
}

export default function Shell() {
  const auth = useAuth();
  const { user, role, roles } = auth;
  const toast = useToast();
  const nav = useNavigate();
  const loc = useLocation();
  const [side, setSide] = useState(false);
  const [bell, setBell] = useState(false);
  const [summary, setSummary] = useState({});
  const [notifs, setNotifs] = useState([]);
  const bellRef = useRef(null);

  const loadSummary = useCallback(() => { get('/notifications/summary').then((d) => setSummary(d || {})).catch(() => {}); }, []);
  useEffect(() => { loadSummary(); const t = setInterval(loadSummary, 60000); return () => clearInterval(t); }, [loadSummary, role, loc.pathname]);

  // الإشعارات الفورية عبر SignalR
  useEffect(() => {
    const conn = new signalR.HubConnectionBuilder()
      .withUrl('/hubs/notifications', { accessTokenFactory: () => tokenStore.get() || '' })
      .withAutomaticReconnect().configureLogging(signalR.LogLevel.None).build();
    conn.on('notify', (n) => { toast(n.text); loadSummary(); });
    conn.start().catch(() => { /* يعمل التحديث الدوري كبديل */ });
    return () => { conn.stop(); };
  }, [role, toast, loadSummary]);

  useEffect(() => { setSide(false); setBell(false); }, [loc.pathname]);
  useEffect(() => {
    if (!bell) return;
    get('/notifications', { pageSize: 8 }).then((d) => setNotifs(d.items)).catch(() => {});
    const h = (e) => { if (bellRef.current && !bellRef.current.contains(e.target)) setBell(false); };
    document.addEventListener('mousedown', h);
    return () => document.removeEventListener('mousedown', h);
  }, [bell]);

  const openNotif = async (n) => {
    if (!n.isRead) { try { await post(`/notifications/${n.id}/read`); } catch { /* */ } }
    setBell(false); loadSummary();
    if (n.link) nav(n.link);
  };
  const readAll = async () => { await post('/notifications/read-all'); setNotifs((x) => x.map((n) => ({ ...n, isRead: true }))); loadSummary(); };
  const onRole = async (r) => {
    try { await auth.switchRole(r); toast(`تم التبديل إلى دور ${ROLE_NAMES[r]}`); nav('/'); } catch (e) { toast(e.message); }
  };

  const counts = { '/messages': summary.inboxUnread, '/reports': summary.pendingReports, '/distribution': summary.pendingPlans };
  const path = '/' + (loc.pathname.split('/')[1] || '');

  return <div className="shell">
    <aside className={`side ${side ? 'open' : ''}`} aria-label="القائمة الرئيسية">
      <div className="brand"><div className="seal">ج.م</div><div><b>الإرشاد الأكاديمي</b><small>جامعة المنوفية · المرحلة الأولى</small></div></div>
      <nav className="nav">
        {NAV.map(([g, items]) => {
          const vis = items.filter((i) => i[3](auth));
          if (!vis.length) return null;
          return <div key={g} style={{ display: 'contents' }}><div className="grp">{g}</div>
            {vis.map(([to, label, icon]) => <NavLink key={to} to={to} end={to === '/'} className={({ isActive }) => (isActive ? 'on' : '')}>
              <Icon name={icon} /><span>{label}</span>{counts[to] ? <span className="cnt">{nf(counts[to])}</span> : null}
            </NavLink>)}</div>;
        })}
      </nav>
      <div className="side-foot">{scopeLabel(user, role)}<br />منظومة AAMS – الإصدار 1.0</div>
    </aside>
    <div className={`scrim ${side ? 'open' : ''}`} onClick={() => setSide(false)} />
    <div className="main">
      <header className="top">
        <button className="iconbtn menu-btn" onClick={() => setSide(!side)} aria-label="القائمة"><Icon name="menu" /></button>
        <div className="ttlwrap"><h1>{TITLES[path] || 'منظومة الإرشاد الأكاديمي'}</h1><div className="crumb">{ROLE_NAMES[role]} · {scopeLabel(user, role)}</div></div>
        <span className="sp" />
        <div style={{ position: 'relative' }} ref={bellRef}>
          <button className="iconbtn" onClick={() => setBell(!bell)} aria-label="الإشعارات"><Icon name="bell" />{summary.unread ? <span className="dot">{summary.unread}</span> : null}</button>
          {bell && <div className="card notif-pop">
            <div className="card-h"><h3>الإشعارات</h3><span className="sp" /><button className="btn sm" onClick={readAll}>تعليم الكل كمقروء</button></div>
            <div className="list">{notifs.length ? notifs.map((n) => <div key={n.id} className={`li click ${n.isRead ? '' : 'unread'}`} onClick={() => openNotif(n)}>
              <div className="grow"><div className="ttl" style={{ fontWeight: n.isRead ? 400 : 600 }}>{n.text}</div><div className="small muted">{ago(n.createdAt)}</div></div></div>)
              : <div className="empty">لا توجد إشعارات</div>}</div>
            <div style={{ padding: '10px 16px', borderTop: '1px solid var(--line)' }}><NavLink to="/notifications">عرض كل الإشعارات</NavLink></div>
          </div>}
        </div>
        <button className="iconbtn" onClick={toggleTheme} aria-label="تبديل المظهر"><Icon name="moon" /></button>
        <div className="who">
          <Avatar name={user?.fullName} />
          <div><div className="nm">{user?.fullName}</div>
            {roles.length > 1
              ? <select value={role} onChange={(e) => onRole(e.target.value)} aria-label="الدور الحالي">{roles.map((r) => <option key={r.code} value={r.code}>{r.nameAr}</option>)}</select>
              : <span className="small muted">{ROLE_NAMES[role]}</span>}</div>
          <button className="iconbtn" style={{ width: 30, height: 30 }} onClick={() => nav('/profile')} aria-label="حسابي"><Icon name="user" /></button>
          <button className="iconbtn" style={{ width: 30, height: 30 }} onClick={() => auth.logout()} aria-label="تسجيل الخروج"><Icon name="logout" /></button>
        </div>
      </header>
      <main className="content"><Outlet context={{ summary, reloadSummary: loadSummary }} /></main>
    </div>
  </div>;
}
