import { useEffect, useState } from 'react';
import { post, put } from '../api';
import { scopeKind, useAuth } from '../auth';
import { Avatar, Card, Field, Icon, Kpi, Loader, MeterRow, Modal, Pager, Pill, Select, Table, useAction, useApi, useDebounced } from '../components/ui';
import { LEVELS, RANKS, fmtDate, nf, pct, periodLabel, reportStatus, REPORT_TYPES } from '../labels';

export default function Advisors() {
  const a = useAuth();
  if (a.role === 'ADV') return <AdvisorProfile id={a.user.id} self />;
  return <AdvisorList />;
}

function AdvisorList() {
  const a = useAuth();
  const sk = scopeKind(a.role);
  const lk = useApi('/lookups');
  const [f, setF] = useState({ search: '', facultyId: '', departmentId: '', status: '' });
  const [page, setPage] = useState(1);
  const ds = useDebounced(f.search);
  const q = useApi('/advisors', { ...f, search: ds, page, pageSize: 50 });
  const [view, setView] = useState(null);
  const [edit, setEdit] = useState(null);
  const [assign, setAssign] = useState(false);
  const full = a.can('advisors', 2);
  useEffect(() => setPage(1), [ds, f.facultyId, f.departmentId, f.status]);

  const fac = sk === 'fac' ? a.user.facultyId : f.facultyId;
  const depts = (lk.data?.departments || []).filter((d) => !fac || String(d.facultyId) === String(fac));

  return <>
    <Loader q={q}>{(d) => <div className="kpis">
      <Kpi label="إجمالي المرشدين" value={nf(d.summary?.total || 0)} />
      <Kpi label="مكلفون حاليًا" value={nf(d.summary?.active || 0)} tone="good" />
      <Kpi label="انتهى تكليفهم" value={nf((d.summary?.total || 0) - (d.summary?.active || 0))} />
      <Kpi label="تجاوزوا العبء" value={nf(d.summary?.overLoad || 0)} tone={d.summary?.overLoad ? 'alert' : ''} />
      <Kpi label="متوسط الطلاب لكل مرشد" value={nf(d.summary?.active ? Math.round((d.summary.assignedStudents || 0) / d.summary.active) : 0)} />
    </div>}</Loader>
    <Card>
      <div className="card-h toolbar">
        <input className="inp" placeholder="بحث باسم المرشد" value={f.search} onChange={(e) => setF({ ...f, search: e.target.value })} />
        {sk === 'uni' && <Select value={f.facultyId} onChange={(v) => setF({ ...f, facultyId: v, departmentId: '' })} placeholder="كل الكليات" options={(lk.data?.faculties || []).map((x) => ({ value: x.id, label: x.name }))} />}
        {sk !== 'dept' && <Select value={f.departmentId} onChange={(v) => setF({ ...f, departmentId: v })} placeholder="كل الأقسام" options={depts.map((x) => ({ value: x.id, label: x.name }))} />}
        <Select value={f.status} onChange={(v) => setF({ ...f, status: v })} placeholder="كل الحالات" options={[{ value: 'Active', label: 'مكلف' }, { value: 'Ended', label: 'انتهى التكليف' }]} />
        <span className="sp" />
        {full && <button className="btn p" onClick={() => setAssign(true)}><Icon name="plus" /> تعيين مرشد أكاديمي</button>}
      </div>
      <Loader q={q}>{(d) => <>
        <Table rows={d.items} empty="لا يوجد مرشدون مطابقون" columns={[
          { h: 'المرشد', r: (x) => <><button className="inline-link" onClick={() => setView(x.id)}>{x.fullName}</button>{x.isCoordinator ? <> <span className="tag acc">منسق</span></> : null}</> },
          { h: 'القسم', cls: 'small', r: (x) => <>{x.departmentName}{sk === 'uni' && <div className="muted">{x.facultyName}</div>}</> },
          { h: 'الدرجة العلمية', r: (x) => x.academicRank },
          { h: 'العبء الإرشادي', r: (x) => <MeterRow value={x.studentsCount} max={x.maxLoad} label={`${nf(x.studentsCount)}/${nf(x.maxLoad)}`} /> },
          { h: 'الساعات المكتبية', cls: 'small', r: (x) => x.officeHours || '—' },
          { h: `تقرير ${periodLabel(d.period)}`, r: (x) => x.status === 'Active' ? (x.lastReportStatus ? <Pill tone={reportStatus({ status: x.lastReportStatus, stage: x.lastReportStage })[1]}>{reportStatus({ status: x.lastReportStatus, stage: x.lastReportStage })[0]}</Pill> : <Pill>لم يُرسل</Pill>) : '—' },
          { h: 'الحالة', r: (x) => x.status === 'Active' ? <Pill tone="ok">مكلف</Pill> : <Pill>انتهى التكليف</Pill> },
          { h: '', r: (x) => full ? <button className="btn sm" onClick={() => setEdit(x.id)}>تعديل</button> : null }]} />
        <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></>}</Loader>
    </Card>
    {view && <Modal wide title="ملف المرشد" onClose={() => setView(null)}><AdvisorProfile id={view} onEdit={full ? () => { setEdit(view); setView(null); } : null} /></Modal>}
    {edit && <AdvisorEdit id={edit} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); q.reload(); }} />}
    {assign && <AssignAdvisor onClose={() => setAssign(false)} onSaved={() => { setAssign(false); q.reload(); }} />}
  </>;
}

export function AdvisorProfile({ id, self, onEdit }) {
  const q = useApi(`/advisors/${id}`);
  const [edit, setEdit] = useState(false);
  return <Loader q={q}>{(d) => {
    const x = d.advisor;
    return <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      <div className="grid g2">
        <Card title="الملف الإلكتروني للمرشد"><div className="card-b">
          <div className="row" style={{ marginBottom: 14 }}><Avatar name={x.fullName} size={48} /><div><b style={{ fontSize: 16 }}>{x.fullName}</b><div className="small muted">{x.email}</div></div></div>
          <dl className="dl">
            <dt>الكلية</dt><dd>{x.facultyName}</dd><dt>القسم</dt><dd>{x.departmentName}</dd><dt>البرنامج الأكاديمي</dt><dd>{x.programName || '—'}</dd>
            <dt>الدرجة العلمية</dt><dd>{x.academicRank}</dd><dt>التخصص</dt><dd>{x.specialization || '—'}</dd>
            <dt>العبء الإرشادي</dt><dd className="num">{nf(d.students.length)} من {nf(x.maxLoad)} طالب</dd>
            <dt>الساعات المكتبية</dt><dd>{x.officeHours || '—'}</dd><dt>المكتب</dt><dd>{x.officeLocation || '—'}</dd>
            <dt>فترة التكليف</dt><dd>{fmtDate(x.assignmentStart)} ← {x.assignmentEnd ? fmtDate(x.assignmentEnd) : 'مستمر'}</dd>
            <dt>الحالة</dt><dd>{x.status === 'Active' ? <Pill tone="ok">مكلف</Pill> : <Pill>انتهى التكليف</Pill>}</dd>
          </dl>
          {(self || onEdit) && <div className="row" style={{ marginTop: 14 }}><button className="btn" onClick={() => (self ? setEdit(true) : onEdit())}>{self ? 'تحديث الساعات المكتبية' : 'تعديل'}</button></div>}
        </div></Card>
        <Card title="مؤشرات الأداء"><div className="card-b"><div className="kpis" style={{ gridTemplateColumns: 'repeat(2,minmax(0,1fr))' }}>
          <Kpi label="الطلاب" value={nf(d.students.length)} /><Kpi label="الجلسات المسجلة" value={nf(d.sessionsCount)} />
          <Kpi label="التقارير الشهرية المرسلة" value={nf(d.monthlySubmitted)} />
          <Kpi label="الالتزام بالموعد" value={`${pct(d.monthlyOnTime, d.monthlySubmitted)}%`} tone={pct(d.monthlyOnTime, d.monthlySubmitted) >= 90 ? 'good' : 'hl'} /></div></div></Card>
      </div>
      {!self && <Card title={`الطلاب المكلف بهم (${nf(d.students.length)})`}><Table rows={d.students} columns={[
        { h: 'الرقم الجامعي', n: 1, r: (s) => s.studentCode }, { h: 'الطالب', r: (s) => s.fullName }, { h: 'المستوى', r: (s) => LEVELS[s.studyLevel - 1] }, { h: 'المعدل', n: 1, r: (s) => s.gpa ?? '—' }]} /></Card>}
      <Card title="التقارير"><Table rows={d.reports} empty="لا توجد تقارير" columns={[
        { h: 'التقرير', r: (r) => r.title }, { h: 'النوع', r: (r) => REPORT_TYPES[r.reportType] }, { h: 'الفترة', r: (r) => periodLabel(r.period) },
        { h: 'الحالة', r: (r) => { const [l, t] = reportStatus(r); return <Pill tone={t}>{l}</Pill>; } }, { h: 'تاريخ الإرسال', r: (r) => fmtDate(r.submittedAt) }]} /></Card>
      {edit && <AdvisorEdit id={id} self onClose={() => setEdit(false)} onSaved={() => { setEdit(false); q.reload(); }} />}
    </div>;
  }}</Loader>;
}

function AdvisorEdit({ id, self, onClose, onSaved }) {
  const q = useApi(`/advisors/${id}`);
  const [f, setF] = useState(null);
  const [confirmEnd, setConfirmEnd] = useState(false);
  const [run, busy] = useAction();
  useEffect(() => {
    if (q.data && !f) {
      const x = q.data.advisor;
      setF({ academicRank: x.academicRank, specialization: x.specialization || '', programId: x.programId || '', maxLoad: x.maxLoad, officeHours: x.officeHours || '', officeLocation: x.officeLocation || '',
        assignmentStart: x.assignmentStart?.slice(0, 10) || '', assignmentEnd: x.assignmentEnd?.slice(0, 10) || '' });
    }
  }, [q.data, f]);
  const save = () => run(() => put(`/advisors/${id}`, { ...f, programId: f.programId ? +f.programId : null, maxLoad: +f.maxLoad, assignmentStart: f.assignmentStart || null, assignmentEnd: f.assignmentEnd || null }), 'تم حفظ بيانات المرشد').then((r) => r && onSaved());
  const end = () => run(() => post(`/advisors/${id}/end`), null).then((r) => { if (r) { onSaved(); } });
  const react = () => run(() => post(`/advisors/${id}/reactivate`), 'تمت إعادة التكليف').then((r) => r && onSaved());
  const x = q.data?.advisor;
  return <Modal title={x ? `تعديل بيانات المرشد – ${x.fullName}` : 'تعديل المرشد'} onClose={onClose}
    footer={f && <><button className="btn p" disabled={busy} onClick={save}>حفظ</button>
      {!self && (x.status === 'Active' ? <button className="btn bad" onClick={() => setConfirmEnd(true)}>إنهاء التكليف</button> : <button className="btn" onClick={react}>إعادة التكليف</button>)}
      <button className="btn" onClick={onClose}>إلغاء</button></>}>
    {!f ? <Loader q={q}>{() => null}</Loader> : <>
      {confirmEnd && <div className="note warn" style={{ marginBottom: 14 }}>سيتم إنهاء تكليف <b>{x.fullName}</b> وسيصبح طلابه ({nf(q.data.students.length)}) غير موزعين ويجب إعادة توزيعهم بخطة يعتمدها رئيس القسم.
        <div className="row" style={{ marginTop: 8 }}><button className="btn bad sm" onClick={end}>تأكيد إنهاء التكليف</button><button className="btn sm" onClick={() => setConfirmEnd(false)}>تراجع</button></div></div>}
      <div className="form">
        {!self && <>
          <Field label="الدرجة العلمية"><select className="inp" value={f.academicRank} onChange={(e) => setF({ ...f, academicRank: e.target.value })}>{RANKS.map((r) => <option key={r}>{r}</option>)}</select></Field>
          <Field label="التخصص"><input className="inp" value={f.specialization} onChange={(e) => setF({ ...f, specialization: e.target.value })} /></Field>
          <Field label="البرنامج الأكاديمي"><Select value={f.programId} onChange={(v) => setF({ ...f, programId: v })} placeholder="—" options={q.data.programs.map((p) => ({ value: p.id, label: p.name }))} /></Field>
          <Field label="العبء الإرشادي الأقصى"><input className="inp" type="number" min="1" max="200" value={f.maxLoad} onChange={(e) => setF({ ...f, maxLoad: e.target.value })} /></Field>
          <Field label="بداية التكليف"><input className="inp" type="date" value={f.assignmentStart} onChange={(e) => setF({ ...f, assignmentStart: e.target.value })} /></Field>
          <Field label="نهاية التكليف"><input className="inp" type="date" value={f.assignmentEnd} onChange={(e) => setF({ ...f, assignmentEnd: e.target.value })} /></Field>
        </>}
        <Field label="الساعات المكتبية"><input className="inp" value={f.officeHours} onChange={(e) => setF({ ...f, officeHours: e.target.value })} placeholder="مثال: الأحد والثلاثاء 10–12" /></Field>
        <Field label="المكتب"><input className="inp" value={f.officeLocation} onChange={(e) => setF({ ...f, officeLocation: e.target.value })} /></Field>
      </div></>}
  </Modal>;
}

function AssignAdvisor({ onClose, onSaved }) {
  const q = useApi('/advisors/candidates');
  const [f, setF] = useState({ userId: '', academicRank: 'مدرس', maxLoad: 30, officeHours: '' });
  const [run, busy] = useAction();
  const save = () => run(() => post('/advisors/assign', { ...f, userId: +f.userId, maxLoad: +f.maxLoad }), 'تم تعيين المرشد').then((r) => r && onSaved());
  return <Modal title="تعيين مرشد أكاديمي" onClose={onClose} footer={<><button className="btn p" disabled={busy || !f.userId} onClick={save}>تعيين</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <Loader q={q}>{(rows) => rows.length ? <div className="form">
      <Field label="عضو هيئة التدريس" full hint="إذا لم يكن لعضو هيئة التدريس حساب، يطلب من مدير النظام إنشاؤه أولًا">
        <Select value={f.userId} onChange={(v) => setF({ ...f, userId: v })} placeholder="— اختر —" options={rows.map((u) => ({ value: u.id, label: `${u.fullName} – ${u.departmentName}` }))} /></Field>
      <Field label="الدرجة العلمية"><select className="inp" value={f.academicRank} onChange={(e) => setF({ ...f, academicRank: e.target.value })}>{RANKS.map((r) => <option key={r}>{r}</option>)}</select></Field>
      <Field label="العبء الإرشادي الأقصى"><input className="inp" type="number" value={f.maxLoad} onChange={(e) => setF({ ...f, maxLoad: e.target.value })} /></Field>
      <Field label="الساعات المكتبية" full><input className="inp" value={f.officeHours} onChange={(e) => setF({ ...f, officeHours: e.target.value })} /></Field>
    </div> : <div className="empty">لا يوجد أعضاء هيئة تدريس متاحون للتعيين في نطاقك. يمكن لمدير النظام إنشاء حساب جديد بدور المرشد الأكاديمي.</div>}</Loader>
  </Modal>;
}

