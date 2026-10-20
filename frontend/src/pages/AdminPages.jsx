import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { downloadCsv, get, post, put } from '../api';
import { useAuth } from '../auth';
import { Card, Field, Icon, Kpi, Loader, Modal, Pager, Pill, Select, Table, Tag, useAction, useApi, useDebounced, useToast } from '../components/ui';
import { ROLE_NAMES, fmtDT, fmtDate, nf } from '../labels';

const LVL = ['لا يوجد', 'محدود', 'كامل'];

/* ---------------- مصفوفة الصلاحيات ---------------- */
export function Permissions() {
  const q = useApi('/permissions');
  const [run] = useAction();
  const { refresh } = useAuth();
  const set = (role, perm, level) => run(() => put('/permissions', { role, permission: perm, level })).then((r) => { if (r) { q.reload(); refresh(); } });
  return <>
    <div className="note">اضغط على أي خلية لتغيير مستوى الصلاحية: <b>كامل</b> (إنشاء وتعديل واعتماد)، <b>محدود</b> (عرض فقط، أو إنشاء تقاريره الخاصة للمرشد)، <b>لا يوجد</b>. يمنع النظام الوصول لأي وظيفة غير مصرح بها ويسجل المحاولة في سجل التدقيق.</div>
    <Loader q={q}>{(d) => <Card title="مصفوفة الصلاحيات حسب الدور" actions={<button className="btn sm" onClick={() => run(() => post('/permissions/reset'), 'تمت استعادة الصلاحيات الافتراضية').then(q.reload)}>استعادة الافتراضي</button>}>
      <div className="tw"><table className="matrix"><thead><tr><th>الوظيفة</th>{d.roles.map((r) => <th key={r.code}>{r.nameAr}<div className="small muted">{r.code}</div></th>)}</tr></thead>
        <tbody>{d.permissions.map((p) => <tr key={p.code}><td>{p.nameAr}</td>{d.roles.map((r) => {
          const v = d.matrix[r.code]?.[p.code] ?? 0;
          const locked = r.code === 'ADM' && p.code === 'permissions';
          return <td key={r.code}><button className={`lvl l${v}`} disabled={locked} title={locked ? 'لا يمكن سحب هذه الصلاحية من مدير النظام' : 'اضغط للتغيير'} onClick={() => set(r.code, p.code, (v + 1) % 3)}>{LVL[v]}</button></td>;
        })}</tr>)}</tbody></table></div></Card>}</Loader>
  </>;
}

/* ---------------- الكليات والأقسام ---------------- */
export function Structure() {
  const a = useAuth();
  const ed = a.can('structure', 2);
  const q = useApi('/structure');
  const [modal, setModal] = useState(null);
  const [run] = useAction();
  return <Loader q={q}>{(d) => <>
    <div className="kpis"><Kpi label="الكليات" value={nf(d.faculties.length)} /><Kpi label="الأقسام" value={nf(d.departments.length)} />
      <Kpi label="البرامج" value={nf(d.departments.reduce((s, x) => s + (x.programs ? x.programs.split('|').length : 0), 0))} />
      <Kpi label="الفصل الحالي" value={d.terms.find((t) => t.isCurrent)?.name?.split(' ').pop() || '—'} sub={d.terms.find((t) => t.isCurrent)?.name} /></div>
    {ed && <div className="row"><button className="btn p" onClick={() => setModal({ t: 'fac' })}><Icon name="plus" /> إضافة كلية</button><button className="btn" onClick={() => setModal({ t: 'dept' })}><Icon name="plus" /> إضافة قسم</button><button className="btn" onClick={() => setModal({ t: 'term' })}><Icon name="plus" /> فصل دراسي</button></div>}
    <Card title="الفصول الدراسية"><Table rows={d.terms} columns={[{ h: 'الفصل', r: (t) => t.name }, { h: 'البداية', r: (t) => fmtDate(t.startDate) }, { h: 'النهاية', r: (t) => fmtDate(t.endDate) },
      { h: 'الحالة', r: (t) => t.isCurrent ? <Pill tone="ok">الحالي</Pill> : ed ? <button className="btn sm" onClick={() => run(() => post(`/structure/terms/${t.id}/current`), 'تم التعيين').then(q.reload)}>تعيين كحالي</button> : '' }]} /></Card>
    {d.faculties.map((f) => <Card key={f.id} title={`${f.name} (${f.code})`} actions={ed ? <button className="btn sm" onClick={() => setModal({ t: 'fac', f })}>تعديل</button> : null}>
      <Table rows={d.departments.filter((x) => x.facultyId === f.id)} columns={[
        { h: 'القسم', r: (x) => <b>{x.name}</b> }, { h: 'رئيس القسم', cls: 'small', r: (x) => x.headName || '—' },
        { h: 'البرامج', cls: 'small', r: (x) => (x.programs || '').split('|').filter(Boolean).map((p) => <Tag key={p}>{p}</Tag>) },
        { h: 'المستويات', n: 1, r: (x) => nf(x.levelsCount) }, { h: 'المرشدون', n: 1, r: (x) => nf(x.advisorsCount) }, { h: 'الطلاب', n: 1, r: (x) => nf(x.studentsCount) },
        { h: '', r: (x) => ed ? <button className="btn sm" onClick={() => setModal({ t: 'dept', x })}>تعديل</button> : null }]} /></Card>)}
    {modal?.t === 'fac' && <FacultyModal f={modal.f} onClose={() => setModal(null)} onSaved={() => { setModal(null); q.reload(); }} />}
    {modal?.t === 'dept' && <DeptModal x={modal.x} faculties={d.faculties} onClose={() => setModal(null)} onSaved={() => { setModal(null); q.reload(); }} />}
    {modal?.t === 'term' && <TermModal onClose={() => setModal(null)} onSaved={() => { setModal(null); q.reload(); }} />}
  </>}</Loader>;
}

function FacultyModal({ f, onClose, onSaved }) {
  const [x, setX] = useState({ code: f?.code || '', name: f?.name || '', isActive: f?.isActive ?? true });
  const [run, busy] = useAction();
  return <Modal title={f ? 'تعديل كلية' : 'إضافة كلية'} onClose={onClose} footer={<><button className="btn p" disabled={busy} onClick={() => run(() => (f ? put(`/structure/faculties/${f.id}`, x) : post('/structure/faculties', x)), 'تم الحفظ').then((r) => r && onSaved())}>حفظ</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form"><Field label="اسم الكلية"><input className="inp" value={x.name} onChange={(e) => setX({ ...x, name: e.target.value })} placeholder="كلية ..." /></Field>
      <Field label="الرمز" hint="يستخدم في التكامل مع الأنظمة الأخرى"><input className="inp" dir="ltr" value={x.code} onChange={(e) => setX({ ...x, code: e.target.value })} /></Field></div></Modal>;
}

function DeptModal({ x, faculties, onClose, onSaved }) {
  const [f, setF] = useState({ facultyId: x?.facultyId || faculties[0]?.id, name: x?.name || '', code: x?.code || '', headUserId: x?.headUserId || '', levelsCount: x?.levelsCount || 4, programs: (x?.programs || '').split('|').filter(Boolean).join('\n') });
  const staff = useApi(x ? `/structure/departments/${x.id}/staff` : null);
  const [run, busy] = useAction();
  const save = () => {
    const body = { ...f, facultyId: +f.facultyId, headUserId: f.headUserId ? +f.headUserId : null, levelsCount: +f.levelsCount, programs: f.programs.split('\n').map((s) => s.trim()).filter(Boolean) };
    run(() => (x ? put(`/structure/departments/${x.id}`, body) : post('/structure/departments', body)), 'تم الحفظ').then((r) => r && onSaved());
  };
  return <Modal title={x ? 'تعديل قسم' : 'إضافة قسم'} onClose={onClose} footer={<><button className="btn p" disabled={busy} onClick={save}>حفظ</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form">
      <Field label="اسم القسم"><input className="inp" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
      <Field label="الكلية"><Select value={f.facultyId} disabled={!!x} onChange={(v) => setF({ ...f, facultyId: v })} options={faculties.map((y) => ({ value: y.id, label: y.name }))} /></Field>
      <Field label="الرمز"><input className="inp" dir="ltr" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} /></Field>
      <Field label="عدد المستويات الدراسية"><input className="inp" type="number" min="1" max="7" value={f.levelsCount} onChange={(e) => setF({ ...f, levelsCount: e.target.value })} /></Field>
      {x && <Field label="رئيس القسم" full hint="يُمنح دور رئيس القسم تلقائيًا"><Loader q={staff}>{(rows) => <Select value={f.headUserId} onChange={(v) => setF({ ...f, headUserId: v })} placeholder="— غير محدد —" options={rows.map((u) => ({ value: u.id, label: u.fullName }))} />}</Loader></Field>}
      <Field label="البرامج الأكاديمية" hint="برنامج في كل سطر" full><textarea className="inp" value={f.programs} onChange={(e) => setF({ ...f, programs: e.target.value })} /></Field>
    </div></Modal>;
}

function TermModal({ onClose, onSaved }) {
  const [f, setF] = useState({ name: '', startDate: '', endDate: '', isCurrent: false });
  const [run, busy] = useAction();
  return <Modal title="إضافة فصل دراسي" onClose={onClose} footer={<><button className="btn p" disabled={busy} onClick={() => run(() => post('/structure/terms', f), 'تم الحفظ').then((r) => r && onSaved())}>حفظ</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form"><Field label="الاسم" full><input className="inp" value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} placeholder="الفصل الثاني 2026/2027" /></Field>
      <Field label="البداية"><input className="inp" type="date" value={f.startDate} onChange={(e) => setF({ ...f, startDate: e.target.value })} /></Field>
      <Field label="النهاية"><input className="inp" type="date" value={f.endDate} onChange={(e) => setF({ ...f, endDate: e.target.value })} /></Field>
      <label className="row small full"><input type="checkbox" checked={f.isCurrent} onChange={(e) => setF({ ...f, isCurrent: e.target.checked })} /> تعيينه الفصل الحالي</label></div></Modal>;
}

/* ---------------- سجل التدقيق ---------------- */
export function Audit() {
  const [f, setF] = useState({ search: '', action: '', from: '', to: '' });
  const [page, setPage] = useState(1);
  const ds = useDebounced(f.search);
  const params = { ...f, search: ds };
  const q = useApi('/audit', { ...params, page, pageSize: 100 });
  const acts = useApi('/audit/actions');
  const [run] = useAction();
  useEffect(() => setPage(1), [ds, f.action, f.from, f.to]);
  const exportCsv = () => run(async () => {
    const d = await get('/audit', { ...params, page: 1, pageSize: 500 });
    downloadCsv('سجل-التدقيق.csv', [{ key: 'createdAt', label: 'التاريخ والوقت' }, { key: 'userName', label: 'المستخدم' }, { key: 'activeRole', label: 'الدور' }, { key: 'action', label: 'العملية' }, { key: 'details', label: 'التفاصيل' }, { key: 'ipAddress', label: 'IP' }],
      d.items.map((x) => ({ ...x, createdAt: fmtDT(x.createdAt), activeRole: ROLE_NAMES[x.activeRole] || '' })));
  });
  return <>
    <div className="note">يسجل النظام كل عملية: الدخول والخروج، الإنشاء والتعديل والحذف، إرسال التقارير واعتمادها، وتغيير الصلاحيات، مع اسم المستخدم والتاريخ والوقت وعنوان IP. السجل للقراءة فقط ولا يمكن تعديله أو حذفه.</div>
    <Card>
      <div className="card-h toolbar">
        <input className="inp" placeholder="بحث في التفاصيل أو المستخدم أو IP" value={f.search} onChange={(e) => setF({ ...f, search: e.target.value })} />
        <Select value={f.action} onChange={(v) => setF({ ...f, action: v })} placeholder="كل العمليات" options={(acts.data || []).map((x) => ({ value: x, label: x }))} />
        <span className="small muted">من</span><input className="inp" type="date" value={f.from} onChange={(e) => setF({ ...f, from: e.target.value })} />
        <span className="small muted">إلى</span><input className="inp" type="date" value={f.to} onChange={(e) => setF({ ...f, to: e.target.value })} />
        <span className="sp" /><button className="btn sm" onClick={exportCsv}><Icon name="dl" /> تصدير CSV</button>
      </div>
      <Loader q={q}>{(d) => <>
        <Table rows={d.items} empty="لا توجد سجلات مطابقة" columns={[
          { h: 'التاريخ والوقت', cls: 'small num', r: (x) => <span style={{ whiteSpace: 'nowrap' }}>{fmtDT(x.createdAt)}</span> },
          { h: 'المستخدم', cls: 'small', r: (x) => <>{x.userName || 'النظام'}{x.activeRole && <div className="muted">{ROLE_NAMES[x.activeRole]}</div>}</> },
          { h: 'العملية', r: (x) => <Tag acc={/مرفوض|فاشل|إيقاف|حذف/.test(x.action)}>{x.action}</Tag> },
          { h: 'التفاصيل', cls: 'small', r: (x) => x.details }, { h: 'عنوان IP', cls: 'small num', r: (x) => <span dir="ltr">{x.ipAddress}</span> }]} />
        <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></>}</Loader>
    </Card>
  </>;
}

/* ---------------- الإشعارات ---------------- */
export function Notifications() {
  const [page, setPage] = useState(1);
  const q = useApi('/notifications', { page, pageSize: 30 });
  const nav = useNavigate();
  const [run] = useAction();
  const open = async (n) => { if (!n.isRead) await post(`/notifications/${n.id}/read`).catch(() => {}); if (n.link) nav(n.link); else q.reload(); };
  return <Loader q={q}>{(d) => <Card title={`الإشعارات (${nf(d.total)})`} actions={<button className="btn sm" onClick={() => run(() => post('/notifications/read-all'), 'تم').then(q.reload)}>تعليم الكل كمقروء</button>}>
    {d.items.length ? <div className="list">{d.items.map((n) => <div key={n.id} className={`li click ${n.isRead ? '' : 'unread'}`} onClick={() => open(n)}>
      <div className="grow"><div className="ttl" style={{ fontWeight: n.isRead ? 400 : 600 }}>{n.text}</div><div className="small muted">{fmtDT(n.createdAt)}</div></div></div>)}</div> : <div className="empty">لا توجد إشعارات</div>}
    <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></Card>}</Loader>;
}

/* ---------------- حسابي ---------------- */
export function Profile() {
  const a = useAuth();
  const u = a.user;
  const toast = useToast();
  const [pw, setPw] = useState({ cur: '', n1: '', n2: '' });
  const logs = useApi('/audit', a.can('audit') ? { userId: u.id, pageSize: 10 } : null);
  const change = async () => {
    if (pw.n1 !== pw.n2) { toast('كلمتا المرور غير متطابقتين'); return; }
    try { await a.changePassword(pw.cur, pw.n1); setPw({ cur: '', n1: '', n2: '' }); toast('تم تحديث كلمة المرور'); } catch (e) { toast(e.message); }
  };
  return <><div className="grid g2">
    <Card title="بياناتي"><div className="card-b"><dl className="dl"><dt>الاسم</dt><dd>{u.fullName}</dd><dt>البريد</dt><dd dir="ltr" style={{ textAlign: 'right' }}>{u.email}</dd>
      <dt>الأدوار</dt><dd>{a.roles.map((r) => <Tag key={r.code}>{r.nameAr}</Tag>)}</dd><dt>الكلية</dt><dd>{u.facultyName || 'الجامعة'}</dd>{u.departmentName && <><dt>القسم</dt><dd>{u.departmentName}</dd></>}
      <dt>آخر دخول</dt><dd>{fmtDT(u.lastLoginAt)}</dd></dl></div></Card>
    <Card title="تغيير كلمة المرور"><div className="card-b"><div className="form" style={{ gridTemplateColumns: 'minmax(0,1fr)' }}>
      <Field label="كلمة المرور الحالية"><input className="inp" type="password" autoComplete="current-password" value={pw.cur} onChange={(e) => setPw({ ...pw, cur: e.target.value })} /></Field>
      <Field label="كلمة المرور الجديدة" hint="8 أحرف على الأقل وتحتوي على حروف وأرقام"><input className="inp" type="password" autoComplete="new-password" value={pw.n1} onChange={(e) => setPw({ ...pw, n1: e.target.value })} /></Field>
      <Field label="تأكيد كلمة المرور"><input className="inp" type="password" autoComplete="new-password" value={pw.n2} onChange={(e) => setPw({ ...pw, n2: e.target.value })} /></Field>
      <div><button className="btn p" onClick={change}>تحديث كلمة المرور</button></div></div></div></Card>
  </div>
    {a.can('audit') && <Loader q={logs}>{(d) => <Card title="آخر عملياتي"><Table rows={d.items} columns={[{ h: 'التاريخ والوقت', r: (x) => fmtDT(x.createdAt) }, { h: 'العملية', r: (x) => x.action }, { h: 'عنوان IP', r: (x) => <span dir="ltr">{x.ipAddress}</span> }]} /></Card>}</Loader>}
  </>;
}

