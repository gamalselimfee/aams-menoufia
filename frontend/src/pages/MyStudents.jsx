import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { del, post } from '../api';
import { Card, Checks, Field, Icon, Loader, Modal, Pager, Pill, Table, Tabs, useAction, useApi, useDebounced } from '../components/ui';
import { LEVELS, SESSION_KIND, SESSION_TOPICS, fmtDate, nf, todayStr } from '../labels';

export default function MyStudents() {
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') || 'students';
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const ds = useDebounced(search);
  const students = useApi('/students', { search: ds, page, pageSize: 50 });
  const sessions = useApi(tab === 'sessions' ? '/sessions' : null);
  const [form, setForm] = useState(sp.get('new') === '1');
  const [run] = useAction();

  useEffect(() => { setPage(1); }, [ds]);

  return <>
    <Tabs value={tab} onChange={(k) => setSp({ tab: k })} items={[['students', 'طلابي', students.data?.total], ['sessions', 'الجلسات الإرشادية', sessions.data?.length]]} />
    {tab === 'students' ? <Card>
      <div className="card-h"><input className="inp" style={{ maxWidth: 300 }} placeholder="بحث بالاسم أو الرقم الجامعي" value={search} onChange={(e) => setSearch(e.target.value)} />
        <span className="sp" /><span className="small muted">لا يظهر لك إلا الطلاب المكلف بهم</span></div>
      <Loader q={students}>{(d) => <>
        <Table rows={d.items} columns={[
          { h: 'الرقم الجامعي', n: 1, r: (s) => s.studentCode }, { h: 'الطالب', r: (s) => s.fullName },
          { h: 'المستوى', r: (s) => LEVELS[s.studyLevel - 1] }, { h: 'المعدل التراكمي', n: 1, r: (s) => s.gpa ?? '—' },
          { h: 'الجلسات', n: 1, r: (s) => nf(s.sessionsCount) },
          { h: 'الحالة', r: (s) => s.gpa != null && s.gpa < 2 ? <Pill tone="bad">متعثر</Pill> : s.studyLevel === 1 ? <Pill tone="info">مستجد</Pill> : <Pill tone="ok">منتظم</Pill> }]} />
        <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></>}</Loader>
      <p className="small muted" style={{ margin: 0, padding: '0 16px 14px' }}>المعدلات تُحدَّث حاليًا يدويًا أو بالاستيراد، وفي المرحلة الثالثة تُجلب تلقائيًا من نظام ابن الهيثم.</p>
    </Card>
      : <Card title="سجل الجلسات الإرشادية" actions={<button className="btn p" onClick={() => setForm(true)}><Icon name="plus" /> تسجيل جلسة</button>}>
        <Loader q={sessions}>{(rows) => <Table rows={rows} empty="لم تُسجل جلسات بعد" columns={[
          { h: 'التاريخ', r: (s) => fmtDate(s.sessionDate) }, { h: 'النوع', r: (s) => <Pill tone={s.kind === 'Individual' ? 'pr' : 'info'}>{SESSION_KIND[s.kind]}</Pill> },
          { h: 'الموضوع', r: (s) => s.topic }, { h: 'عدد الطلاب', n: 1, r: (s) => nf(s.studentsCount) },
          { h: 'الطلاب', cls: 'small', r: (s) => (s.studentNames || '').split('، ').slice(0, 2).join('، ') + (s.studentsCount > 2 ? ' …' : '') },
          { h: '', r: (s) => <button className="btn sm bad" onClick={() => run(() => del(`/sessions/${s.id}`), 'تم حذف الجلسة').then(sessions.reload)}>حذف</button> }]} />}</Loader>
      </Card>}
    {form && <SessionForm onClose={() => setForm(false)} onSaved={() => { setForm(false); setSp({ tab: 'sessions' }); sessions.reload(); students.reload(); }} />}
  </>;
}

function SessionForm({ onClose, onSaved }) {
  const all = useApi('/students', { pageSize: 200 });
  const [f, setF] = useState({ sessionDate: todayStr(), kind: 'Individual', topic: SESSION_TOPICS[0], notes: '', studentIds: [] });
  const [run, busy] = useAction();
  const save = () => run(() => post('/sessions', { ...f, sessionDate: f.sessionDate }), 'تم تسجيل الجلسة').then((r) => r && onSaved());
  return <Modal title="تسجيل جلسة إرشادية" onClose={onClose} footer={<><button className="btn p" disabled={busy} onClick={save}>حفظ الجلسة</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form">
      <Field label="التاريخ"><input className="inp" type="date" value={f.sessionDate} onChange={(e) => setF({ ...f, sessionDate: e.target.value })} /></Field>
      <Field label="نوع الجلسة"><select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}><option value="Individual">فردية</option><option value="Group">جماعية</option></select></Field>
      <Field label="الموضوع" full><select className="inp" value={f.topic} onChange={(e) => setF({ ...f, topic: e.target.value })}>{SESSION_TOPICS.map((t) => <option key={t}>{t}</option>)}</select></Field>
      <div className="f full">الطلاب الحاضرون
        <Loader q={all}>{(d) => <Checks items={d.items.map((s) => ({ value: s.id, label: s.fullName }))} value={f.studentIds} onChange={(v) => setF({ ...f, studentIds: v })} />}</Loader></div>
      <Field label="ملاحظات" full><textarea className="inp" value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
    </div>
  </Modal>;
}
