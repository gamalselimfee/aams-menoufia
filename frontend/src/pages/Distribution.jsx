import { useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { del, post, put } from '../api';
import { scopeKind, useAuth } from '../auth';
import { Bars, Card, Field, Icon, Kpi, Loader, Modal, Pager, Pill, Select, Steps, Table, Tabs, Timeline, useAction, useApi, useDebounced, useToast } from '../components/ui';
import { LEVELS, PLAN_STATUS, fmtDate, nf, pct } from '../labels';

export default function Distribution() {
  const a = useAuth();
  const sk = scopeKind(a.role);
  const [sp, setSp] = useSearchParams();
  const tab = sp.get('tab') || (sp.get('plan') ? 'plans' : 'students');
  const [planId, setPlanId] = useState(sp.get('plan') ? +sp.get('plan') : null);
  const lk = useApi('/lookups');
  const [f, setF] = useState({ search: '', facultyId: '', departmentId: '', level: '', unassigned: '' });
  const [page, setPage] = useState(1);
  const ds = useDebounced(f.search);
  const students = useApi('/students', { ...f, search: ds, page, pageSize: 50 });
  const plans = useApi('/plans');
  const [transfer, setTransfer] = useState(null);
  const [importOpen, setImportOpen] = useState(false);
  const [run] = useAction();
  const isDco = a.role === 'DCO';
  const canImport = a.can('distribution', 2) && ['ADM', 'UAU', 'UAM', 'FAU', 'FAM', 'DCO'].includes(a.role);
  useEffect(() => setPage(1), [ds, f.facultyId, f.departmentId, f.level, f.unassigned]);

  const createPlan = async () => {
    const r = await run(() => post('/plans'));
    if (r) { setSp({ tab: 'plans' }); setPlanId(r.id); plans.reload(); }
  };
  useEffect(() => { if (sp.get('create') === '1' && isDco) createPlan(); /* eslint-disable-next-line */ }, []);

  const fac = sk === 'fac' ? a.user.facultyId : f.facultyId;
  const depts = (lk.data?.departments || []).filter((d) => !fac || String(d.facultyId) === String(fac));
  const sum = students.data?.summary || {};
  const actCount = (plans.data?.items || []).filter((p) => p.canAct).length;

  return <>
    <div className="kpis">
      <Kpi label="الطلاب" value={nf(sum.total || 0)} />
      <Kpi label="موزعون" value={nf((sum.total || 0) - (sum.unassigned || 0))} sub={`${pct((sum.total || 0) - (sum.unassigned || 0), sum.total)}% من الطلاب`} tone="good" />
      <Kpi label="غير موزعين" value={nf(sum.unassigned || 0)} tone={sum.unassigned ? 'alert' : ''} />
      <Kpi label="خطط بانتظار إجرائك" value={nf(actCount)} tone={actCount ? 'hl' : ''} />
    </div>
    <Tabs value={tab} onChange={(k) => setSp({ tab: k })} items={[['students', 'الطلاب', students.data?.total], ['plans', 'خطط التوزيع والنقل', plans.data?.items?.length]]} />
    {tab === 'students' ? <>
      {sum.unassigned > 0 && <div className="note warn">يوجد <b>{nf(sum.unassigned)}</b> طالب غير موزع على مرشد أكاديمي. {isDco ? <button className="inline-link" onClick={createPlan}>إنشاء خطة توزيع</button> : 'يتولى منسق القسم إعداد خطة التوزيع.'}</div>}
      <Card>
        <div className="card-h toolbar">
          <input className="inp" placeholder="بحث بالاسم أو الرقم الجامعي" value={f.search} onChange={(e) => setF({ ...f, search: e.target.value })} />
          {sk === 'uni' && <Select value={f.facultyId} onChange={(v) => setF({ ...f, facultyId: v, departmentId: '' })} placeholder="كل الكليات" options={(lk.data?.faculties || []).map((x) => ({ value: x.id, label: x.name }))} />}
          {sk !== 'dept' && <Select value={f.departmentId} onChange={(v) => setF({ ...f, departmentId: v })} placeholder="كل الأقسام" options={depts.map((x) => ({ value: x.id, label: x.name }))} />}
          <Select value={f.level} onChange={(v) => setF({ ...f, level: v })} placeholder="كل المستويات" options={LEVELS.slice(0, 5).map((l, i) => ({ value: i + 1, label: l }))} />
          <Select value={f.unassigned} onChange={(v) => setF({ ...f, unassigned: v })} placeholder="الكل" options={[{ value: 'true', label: 'غير الموزعين فقط' }]} />
          <span className="sp" />
          {canImport && <button className="btn" onClick={() => setImportOpen(true)}><Icon name="upload" /> استيراد طلاب</button>}
          {isDco && <button className="btn p" onClick={createPlan}><Icon name="plus" /> خطة توزيع جديدة</button>}
        </div>
        <Loader q={students}>{(d) => <>
          <Table rows={d.items} empty="لا يوجد طلاب مطابقون" columns={[
            { h: 'الرقم الجامعي', n: 1, r: (s) => s.studentCode }, { h: 'الطالب', r: (s) => s.fullName },
            { h: 'القسم', cls: 'small', r: (s) => s.departmentName }, { h: 'المستوى', r: (s) => LEVELS[s.studyLevel - 1] },
            { h: 'المرشد الأكاديمي', r: (s) => s.advisorName || <Pill tone="warn">غير موزع</Pill> },
            { h: 'الحساب', r: () => <Pill tone="pr">مُنشأ</Pill> },
            { h: '', r: (s) => isDco && s.advisorId ? <button className="btn sm" onClick={() => setTransfer(s)}>نقل</button> : null }]} />
          <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></>}</Loader>
      </Card></>
      : <Card><Loader q={plans}>{(d) => <Table rows={d.items} empty="لا توجد خطط" columns={[
        { h: 'النوع', r: (p) => <Pill tone={p.kind === 'Transfer' ? 'info' : 'pr'}>{p.kind === 'Transfer' ? 'نقل' : 'توزيع'}</Pill> },
        { h: 'القسم', r: (p) => <>{p.departmentName}{sk === 'uni' && <div className="small muted">{p.facultyName}</div>}</> },
        { h: 'الفصل الدراسي', cls: 'small', r: (p) => p.termName || '—' }, { h: 'عدد الطلاب', n: 1, r: (p) => nf(p.itemsCount) },
        { h: 'أعدها', cls: 'small', r: (p) => p.createdByName }, { h: 'التاريخ', cls: 'small', r: (p) => fmtDate(p.createdAt) },
        { h: 'الحالة', r: (p) => <Pill tone={PLAN_STATUS[p.status][1]}>{PLAN_STATUS[p.status][0]}</Pill> },
        { h: '', r: (p) => <button className={`btn sm ${p.canAct ? 'p' : ''}`} onClick={() => setPlanId(p.id)}>{p.canAct ? 'مراجعة واعتماد' : p.canEdit ? 'متابعة الإعداد' : 'عرض'}</button> }]} />}</Loader></Card>}
    {planId && <PlanModal id={planId} onClose={() => { setPlanId(null); setSp({ tab: 'plans' }); }} onChanged={() => { plans.reload(); students.reload(); }} />}
    {transfer && <TransferModal s={transfer} onClose={() => setTransfer(null)} onSaved={() => { setTransfer(null); plans.reload(); }} />}
    {importOpen && <ImportModal depts={depts} defaultDept={sk === 'dept' ? a.user.departmentId : ''} onClose={() => setImportOpen(false)} onDone={() => { students.reload(); }} />}
  </>;
}

const STEPS = [['Draft', 'إعداد منسق القسم'], ['PendingHead', 'اعتماد رئيس القسم'], ['PendingUnit', 'اعتماد وحدة الإرشاد بالكلية'], ['Approved', 'التطبيق']];

function PlanModal({ id, onClose, onChanged }) {
  const q = useApi(`/plans/${id}`);
  const [note, setNote] = useState('');
  const [run, busy] = useAction();
  const toast = useToast();
  const act = async (fn, msg, close = true) => { const r = await run(fn, msg); if (r) { onChanged(); if (close) onClose(); else q.reload(); } };

  return <Loader q={q}>{(d) => {
    const p = d.plan; const ed = p.canEdit;
    const idx = { Draft: 0, Returned: 0, PendingHead: 1, PendingUnit: 2, Approved: 4 }[p.status];
    const load = {}; d.advisors.forEach((a) => { load[a.id] = a.currentLoad; });
    if (p.status !== 'Approved') d.items.forEach((it) => { if (it.toAdvisorId) { load[it.toAdvisorId] = (load[it.toAdvisorId] || 0) + 1; if (it.fromAdvisorId && load[it.fromAdvisorId] != null) load[it.fromAdvisorId]--; } });
    const missing = d.items.filter((i) => !i.toAdvisorId).length;
    const setItem = (studentId, toAdvisorId) => act(() => put(`/plans/${id}/items`, { items: [{ studentId, toAdvisorId: toAdvisorId ? +toAdvisorId : null }] }), null, false);
    const kind = p.kind === 'Transfer' ? 'نقل' : 'توزيع';
    return <Modal wide title={`خطة ${kind} – قسم ${p.departmentName}`} onClose={onClose} head={<Pill tone={PLAN_STATUS[p.status][1]}>{PLAN_STATUS[p.status][0]}</Pill>}
      footer={<>
        {ed && <button className="btn p" disabled={busy} onClick={() => missing ? toast('يجب إسناد كل طالب إلى مرشد قبل الإرسال') : act(() => post(`/plans/${id}/submit`, { note }), 'تم إرسال الخطة لرئيس القسم')}><Icon name="send" /> إرسال لرئيس القسم</button>}
        {ed && p.status === 'Draft' && <button className="btn bad" onClick={() => act(() => del(`/plans/${id}`), 'تم حذف المسودة')}>حذف المسودة</button>}
        {p.canAct && <><button className="btn ok" disabled={busy} onClick={() => act(() => post(`/plans/${id}/approve`, { note }), 'تم الاعتماد')}><Icon name="check" /> {p.status === 'PendingHead' ? 'اعتماد رئيس القسم' : 'اعتماد وتطبيق التوزيع'}</button>
          <button className="btn warn" onClick={() => note.trim() ? act(() => post(`/plans/${id}/return`, { note }), 'تمت إعادة الخطة') : toast('اكتب سبب الإعادة في خانة الملاحظات')}>إعادة للتعديل</button></>}
        <button className="btn" onClick={onClose}>إغلاق</button></>}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <Steps steps={STEPS.map(([, l], i) => ({ label: l, state: i < idx ? 'done' : i === idx ? (p.status === 'Returned' ? 'ret' : 'cur') : '' }))} />
        {p.status === 'Returned' && p.returnNote && <div className="note warn"><b>سبب الإعادة:</b> {p.returnNote}</div>}
        {p.note && <div className="note">{p.note}</div>}
        <div className="grid g2">
          <Card title="العبء المتوقع بعد التطبيق"><div className="card-b"><Bars items={d.advisors.map((a) => ({ l: a.fullName, v: load[a.id] || 0, t: (load[a.id] || 0) > a.maxLoad ? 'bad' : '' }))} max={Math.max(1, ...d.advisors.map((a) => a.maxLoad))} /></div></Card>
          <Card title="بيانات الخطة"><div className="card-b"><dl className="dl"><dt>الفصل الدراسي</dt><dd>{p.termName || '—'}</dd><dt>عدد الطلاب</dt><dd className="num">{nf(d.items.length)}</dd>
            <dt>غير مُسند</dt><dd className="num">{missing ? <b style={{ color: 'var(--bad)' }}>{nf(missing)}</b> : '0'}</dd><dt>تاريخ الإنشاء</dt><dd>{fmtDate(p.createdAt)}</dd></dl></div></Card>
        </div>
        {ed && p.kind === 'Distribution' && <div className="row"><button className="btn" disabled={busy} onClick={() => act(() => post(`/plans/${id}/auto`), 'تم التوزيع التلقائي المتوازن', false)}>توزيع تلقائي متوازن</button>
          <span className="small muted">يوزع الطلاب غير المُسندين على المرشدين الأقل عبئًا مع مراعاة الحد الأقصى لكل مرشد.</span></div>}
        <Card title="الطلاب في الخطة"><Table rows={d.items} rowKey={(r) => r.studentId} columns={[
          { h: 'الرقم الجامعي', n: 1, r: (s) => s.studentCode }, { h: 'الطالب', r: (s) => s.fullName }, { h: 'المستوى', r: (s) => LEVELS[s.studyLevel - 1] },
          ...(p.kind === 'Transfer' ? [{ h: 'المرشد الحالي', r: (s) => s.fromAdvisorName }] : []),
          { h: p.kind === 'Transfer' ? 'المرشد الجديد' : 'المرشد المُسند', r: (s) => ed
            ? <select className="inp" style={{ minWidth: 200 }} value={s.toAdvisorId || ''} onChange={(e) => setItem(s.studentId, e.target.value)}>
              <option value="">— اختر مرشدًا —</option>{d.advisors.filter((a) => a.id !== s.fromAdvisorId).map((a) => <option key={a.id} value={a.id}>{a.fullName} ({nf(load[a.id] || 0)}/{nf(a.maxLoad)})</option>)}</select>
            : s.toAdvisorName || <Pill tone="warn">غير مُسند</Pill> }]} /></Card>
        <Card title="سجل الإجراءات"><div className="card-b"><Timeline items={d.history} /></div></Card>
        {(p.canAct || ed) && <Field label="ملاحظات" hint={p.canAct ? 'مطلوبة عند إعادة الخطة للتعديل' : 'اختيارية'}><textarea className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></Field>}
      </div>
    </Modal>;
  }}</Loader>;
}

function TransferModal({ s, onClose, onSaved }) {
  const q = useApi('/advisors', { departmentId: s.departmentId, status: 'Active', pageSize: 200 });
  const [to, setTo] = useState('');
  const [reason, setReason] = useState('');
  const [run, busy] = useAction();
  const save = () => run(() => post('/plans/transfer', { studentId: s.id, toAdvisorId: +to, reason }), 'تم إرسال طلب النقل لرئيس القسم').then((r) => r && onSaved());
  return <Modal title={`نقل الطالب ${s.fullName}`} onClose={onClose} footer={<><button className="btn p" disabled={busy || !to || !reason.trim()} onClick={save}><Icon name="send" /> إرسال طلب النقل</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form">
      <Field label="المرشد الحالي"><input className="inp" value={s.advisorName || ''} readOnly /></Field>
      <Field label="المرشد الجديد"><Loader q={q}>{(d) => <Select value={to} onChange={setTo} placeholder="— اختر —" options={d.items.filter((a) => a.id !== s.advisorId).map((a) => ({ value: a.id, label: `${a.fullName} (${nf(a.studentsCount)}/${nf(a.maxLoad)})` }))} />}</Loader></Field>
      <Field label="سبب النقل" full><textarea className="inp" value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
      <div className="full note">يمر طلب النقل باعتماد رئيس القسم ثم وحدة الإرشاد بالكلية، ويبقى الطالب مع مرشده الحالي حتى الاعتماد النهائي.</div>
    </div>
  </Modal>;
}

/** استيراد الطلاب من ملف CSV: الرقم الجامعي، الاسم، النوع (M/F)، المستوى، المعدل */
function ImportModal({ depts, defaultDept, onClose, onDone }) {
  const [dept, setDept] = useState(defaultDept || '');
  const [rows, setRows] = useState([]);
  const [result, setResult] = useState(null);
  const [run, busy] = useAction();
  const parse = (text) => {
    const lines = text.replace(/^﻿/, '').split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
    const out = [];
    lines.forEach((l, i) => {
      const c = l.split(/[,;\t]/).map((x) => x.replace(/^"|"$/g, '').trim());
      if (i === 0 && !/\d/.test(c[0])) return;   // سطر العناوين
      out.push({ studentCode: c[0], fullName: c[1], gender: c[2] || null, level: c[3] ? +c[3] : 1, gpa: c[4] ? +c[4] : null });
    });
    setRows(out);
  };
  const onFile = (e) => { const file = e.target.files?.[0]; if (!file) return; const r = new FileReader(); r.onload = () => parse(String(r.result)); r.readAsText(file, 'utf-8'); };
  const submit = () => run(() => post('/students/import', { departmentId: +dept, students: rows })).then((r) => { if (r) { setResult(r); onDone(); } });
  const preview = useMemo(() => rows.slice(0, 5), [rows]);
  return <Modal wide title="استيراد بيانات الطلاب" onClose={onClose} footer={<><button className="btn p" disabled={busy || !dept || !rows.length} onClick={submit}><Icon name="upload" /> استيراد {rows.length ? `(${nf(rows.length)})` : ''}</button><button className="btn" onClick={onClose}>إغلاق</button></>}>
    <div className="form">
      <Field label="القسم"><Select value={dept} onChange={setDept} placeholder="— اختر القسم —" options={depts.map((d) => ({ value: d.id, label: d.name }))} /></Field>
      <Field label="ملف CSV" hint="الأعمدة بالترتيب: الرقم الجامعي، الاسم، النوع (M/F)، المستوى، المعدل"><input className="inp" type="file" accept=".csv,text/csv" onChange={onFile} /></Field>
      <div className="full note">يُضاف الطالب الجديد ويُحدَّث الموجود بنفس الرقم الجامعي. لا يغير الاستيراد إسناد الطلاب للمرشدين؛ الطلاب الجدد يظهرون كغير موزعين حتى اعتماد خطة توزيع.</div>
      {preview.length > 0 && <div className="full"><Table rows={preview} rowKey={(r, i) => i} columns={[{ h: 'الرقم الجامعي', r: (r) => r.studentCode }, { h: 'الاسم', r: (r) => r.fullName }, { h: 'النوع', r: (r) => r.gender || '—' }, { h: 'المستوى', n: 1, r: (r) => r.level }, { h: 'المعدل', n: 1, r: (r) => r.gpa ?? '—' }]} />
        <div className="small muted">معاينة أول {nf(preview.length)} من {nf(rows.length)} سطر</div></div>}
      {result && <div className="full note">تمت إضافة {nf(result.inserted)} وتحديث {nf(result.updated)} طالب.{result.errors.length ? <ul style={{ margin: '6px 0 0' }}>{result.errors.slice(0, 10).map((e, i) => <li key={i}>{e}</li>)}</ul> : null}</div>}
    </div>
  </Modal>;
}
