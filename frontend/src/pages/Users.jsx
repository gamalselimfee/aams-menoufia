import { useEffect, useState } from 'react';
import { get, post, put } from '../api';
import { useAuth } from '../auth';
import { Avatar, Card, Field, Icon, Kpi, Loader, Modal, Pager, Pill, Select, Table, Tag, useAction, useApi, useDebounced } from '../components/ui';
import { ROLE_CODES, ROLE_NAMES, ago, nf, roleList } from '../labels';

export default function Users() {
  const me = useAuth().user;
  const lk = useApi('/lookups');
  const [f, setF] = useState({ search: '', role: '', facultyId: '', status: '' });
  const [page, setPage] = useState(1);
  const ds = useDebounced(f.search);
  const q = useApi('/users', { ...f, search: ds, page, pageSize: 50 });
  const [edit, setEdit] = useState(null);
  const [temp, setTemp] = useState(null);
  const [run] = useAction();
  useEffect(() => setPage(1), [ds, f.role, f.facultyId, f.status]);
  const counts = Object.fromEntries((q.data?.roleCounts || []).map((r) => [r.code, r.n]));

  return <>
    <div className="kpis">{ROLE_CODES.filter((r) => r !== 'STD').map((r) => <Kpi key={r} label={ROLE_NAMES[r]} value={nf(counts[r] || 0)} />)}</div>
    <Card>
      <div className="card-h toolbar">
        <input className="inp" placeholder="بحث بالاسم أو البريد" value={f.search} onChange={(e) => setF({ ...f, search: e.target.value })} />
        <Select value={f.role} onChange={(v) => setF({ ...f, role: v })} placeholder="كل الأدوار (عدا الطلاب)" options={ROLE_CODES.map((r) => ({ value: r, label: ROLE_NAMES[r] }))} />
        <Select value={f.facultyId} onChange={(v) => setF({ ...f, facultyId: v })} placeholder="كل الكليات" options={(lk.data?.faculties || []).map((x) => ({ value: x.id, label: x.name }))} />
        <Select value={f.status} onChange={(v) => setF({ ...f, status: v })} placeholder="كل الحالات" options={[{ value: 'active', label: 'نشط' }, { value: 'inactive', label: 'موقوف' }]} />
        <span className="sp" /><button className="btn p" onClick={() => setEdit({})}><Icon name="plus" /> مستخدم جديد</button>
      </div>
      <Loader q={q}>{(d) => <>
        <Table rows={d.items} empty="لا يوجد مستخدمون مطابقون" columns={[
          { h: 'المستخدم', r: (u) => <div className="row" style={{ flexWrap: 'nowrap' }}><Avatar name={u.fullName} /><div><b>{u.fullName}</b><div className="small muted" dir="ltr" style={{ textAlign: 'right' }}>{u.email}</div></div></div> },
          { h: 'الأدوار', r: (u) => roleList(u.roles).map((r) => <Tag key={r} acc={['ADM', 'UAU', 'UAM'].includes(r)}>{ROLE_NAMES[r]}</Tag>) },
          { h: 'الكلية / القسم', cls: 'small', r: (u) => <>{u.facultyName || 'الجامعة'}{u.departmentName && <div className="muted">{u.departmentName}</div>}</> },
          { h: 'آخر دخول', cls: 'small', r: (u) => (u.lastLoginAt ? ago(u.lastLoginAt) : 'لم يدخل بعد') },
          { h: 'الحالة', r: (u) => (u.isActive ? <Pill tone="ok">نشط</Pill> : <Pill tone="bad">موقوف</Pill>) },
          { h: '', r: (u) => <div className="row" style={{ flexWrap: 'nowrap' }}>
            <button className="btn sm" onClick={() => setEdit({ id: u.id })}>تعديل</button>
            <button className={`btn sm ${u.isActive ? 'bad' : ''}`} disabled={u.id === me.id} onClick={() => run(() => post(`/users/${u.id}/toggle`), u.isActive ? 'تم إيقاف الحساب' : 'تم تفعيل الحساب').then(q.reload)}>{u.isActive ? 'إيقاف' : 'تفعيل'}</button>
            <button className="btn sm" onClick={async () => { const r = await run(() => post(`/users/${u.id}/reset-password`)); if (r) setTemp({ name: u.fullName, email: u.email, pw: r.tempPassword }); }}>كلمة المرور</button></div> }]} />
        <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></>}</Loader>
    </Card>
    {edit && <UserForm id={edit.id} lk={lk.data} onClose={() => setEdit(null)} onSaved={(r, x) => { setEdit(null); q.reload(); if (r?.tempPassword) setTemp({ name: x.fullName, email: x.email, pw: r.tempPassword }); }} />}
    {temp && <Modal title="بيانات الدخول المؤقتة" onClose={() => setTemp(null)} footer={<button className="btn p" onClick={() => setTemp(null)}>تم</button>}>
      <p style={{ marginTop: 0 }}>سلّم <b>{temp.name}</b> بيانات الدخول التالية، وسيُطلب منه تغيير كلمة المرور عند أول دخول:</p>
      <dl className="dl"><dt>البريد</dt><dd dir="ltr" style={{ textAlign: 'right' }}>{temp.email}</dd><dt>كلمة المرور المؤقتة</dt><dd><code className="temp" dir="ltr">{temp.pw}</code></dd></dl>
      <button className="btn sm" style={{ marginTop: 12 }} onClick={() => navigator.clipboard?.writeText(temp.pw).catch(() => {})}>نسخ كلمة المرور</button>
    </Modal>}
  </>;
}

function UserForm({ id, lk, onClose, onSaved }) {
  const [f, setF] = useState(id ? null : { fullName: '', email: '', phone: '', roles: [], facultyId: '', departmentId: '', isActive: true });
  const [run, busy] = useAction();
  useEffect(() => {
    if (id) get(`/users/${id}`).then((u) => setF({ fullName: u.fullName, email: u.email, phone: u.phone || '', roles: roleList(u.roles), facultyId: u.facultyId || '', departmentId: u.departmentId || '', isActive: u.isActive }));
  }, [id]);
  if (!f) return null;
  const depts = (lk?.departments || []).filter((d) => String(d.facultyId) === String(f.facultyId));
  const toggleRole = (r, on) => setF({ ...f, roles: on ? [...f.roles, r] : f.roles.filter((x) => x !== r) });
  const save = () => {
    const body = { ...f, facultyId: f.facultyId ? +f.facultyId : null, departmentId: f.departmentId ? +f.departmentId : null };
    run(() => (id ? put(`/users/${id}`, body) : post('/users', body)), id ? 'تم حفظ التعديلات' : 'تم إنشاء الحساب').then((r) => r && onSaved(r, f));
  };
  return <Modal title={id ? 'تعديل مستخدم' : 'مستخدم جديد'} onClose={onClose} footer={<><button className="btn p" disabled={busy} onClick={save}>حفظ</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form">
      <Field label="الاسم بالكامل"><input className="inp" value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
      <Field label="البريد الجامعي"><input className="inp" dir="ltr" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
      <Field label="رقم الهاتف"><input className="inp" dir="ltr" value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} /></Field>
      <Field label="الحالة"><select className="inp" value={f.isActive ? '1' : '0'} onChange={(e) => setF({ ...f, isActive: e.target.value === '1' })}><option value="1">نشط</option><option value="0">موقوف</option></select></Field>
      <div className="f full">الأدوار<span className="h">يمكن ربط المستخدم بأكثر من دور (مثل منسق قسم ومرشد أكاديمي)</span>
        <div className="checks">{ROLE_CODES.map((r) => <label key={r}><input type="checkbox" checked={f.roles.includes(r)} onChange={(e) => toggleRole(r, e.target.checked)} />{ROLE_NAMES[r]}</label>)}</div></div>
      <Field label="الكلية"><Select value={f.facultyId} onChange={(v) => setF({ ...f, facultyId: v, departmentId: '' })} placeholder="— الجامعة —" options={(lk?.faculties || []).map((x) => ({ value: x.id, label: x.name }))} /></Field>
      <Field label="القسم"><Select value={f.departmentId} onChange={(v) => setF({ ...f, departmentId: v })} placeholder="— بدون —" options={depts.map((x) => ({ value: x.id, label: x.name }))} /></Field>
      {!id && <div className="full note">ستُنشأ كلمة مرور مؤقتة تظهر لك بعد الحفظ، ويُرسل إشعار بإضافة المستخدم إلى مدير النظام ومدير وحدة الكلية.</div>}
    </div>
  </Modal>;
}
