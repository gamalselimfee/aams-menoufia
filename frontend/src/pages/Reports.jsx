import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { del, downloadAttachment, get, post, put, uploadFile } from '../api';
import { useAuth } from '../auth';
import { Card, Field, Icon, Kpi, Loader, Modal, Pager, Pill, Select, Steps, Table, Tabs, Timeline, useAction, useApi, useDebounced, useToast } from '../components/ui';
import { ADV_REPORT_TYPES, REPORT_TYPES, STAGES, ago, fmtDT, fmtDate, nf, periodLabel, reportStatus } from '../labels';

const CREATORS = ['ADV', 'DCO', 'FAU', 'FAM', 'UAU', 'UAM'];
const REVIEWERS = ['DCO', 'HOD', 'FAU', 'FAM', 'UAU', 'UAM'];
const NUMS = [['studentsCount', 'عدد الطلاب المكلف بهم'], ['studentsMet', 'عدد الطلاب الذين تمت مقابلتهم'], ['individualSessions', 'عدد الجلسات الفردية'],
  ['groupSessions', 'عدد الجلسات الجماعية'], ['atRiskStudents', 'عدد الطلاب المتعثرين'], ['referredCases', 'حالات محولة (دعم نفسي/اجتماعي)']];
const TEXTS = [['activities', 'الأنشطة والإنجازات'], ['problems', 'المشكلات والصعوبات'], ['recommendations', 'التوصيات والمقترحات']];

export default function Reports() {
  const a = useAuth();
  const [sp, setSp] = useSearchParams();
  const canCreate = CREATORS.includes(a.role) && a.can('reports');
  const showLate = a.role !== 'ADV';
  const [tab, setTab] = useState(sp.get('tab') || (a.role === 'ADV' ? 'mine' : REVIEWERS.includes(a.role) ? 'todo' : 'all'));
  const [f, setF] = useState({ search: '', type: '', status: '', period: '' });
  const [page, setPage] = useState(1);
  const ds = useDebounced(f.search);
  const q = useApi(tab === 'late' ? null : '/reports', { tab, ...f, search: ds, page, pageSize: 50 });
  const late = useApi(showLate && tab === 'late' ? '/reports/late' : null);
  const [openId, setOpenId] = useState(sp.get('id') ? +sp.get('id') : null);
  const [form, setForm] = useState(sp.get('new') === '1' ? { mode: 'new' } : null);
  const [run] = useAction();
  useEffect(() => setPage(1), [tab, ds, f.type, f.status, f.period]);
  useEffect(() => { if (sp.get('new') || sp.get('id')) setSp({}, { replace: true }); /* eslint-disable-next-line */ }, []);

  const c = q.data?.counts || {};
  const tabs = [];
  if (REVIEWERS.includes(a.role)) tabs.push(['todo', 'بانتظار إجرائي', c.todo]);
  if (canCreate) tabs.push(['mine', 'تقاريري', c.mine]);
  if (a.role !== 'ADV') tabs.push(['all', 'جميع التقارير', c.allVisible]);
  if (showLate) tabs.push(['late', 'المتأخرة', late.data?.late?.length]);
  const remind = (ids) => run(() => post('/reports/remind', { advisorIds: ids }), 'تم إرسال التذكير').then(late.reload);

  return <>
    <div className="kpis">
      <Kpi label="بانتظار إجرائي" value={nf(c.todo || 0)} tone={c.todo ? 'hl' : ''} />
      <Kpi label="قيد الاعتماد" value={nf(c.pending || 0)} />
      <Kpi label="معتمدة نهائيًا" value={nf(c.approved || 0)} tone="good" />
      <Kpi label="معادة للتعديل" value={nf(c.returned || 0)} />
    </div>
    <Tabs value={tab} onChange={setTab} items={tabs} />
    {tab === 'late' ? <Loader q={late}>{(d) => <Card title={`المرشدون الذين لم يرفعوا تقرير ${periodLabel(d.period)} (الموعد ${fmtDate(d.deadline)})`}
      actions={d.late.length ? <button className="btn sm" onClick={() => remind(null)}>تذكير الجميع</button> : null}>
      <div className="card-b small muted" style={{ paddingBottom: 0 }}>نسبة الالتزام {d.rate}% · أرسل {nf(d.submitted)} من {nf(d.total)} · في الموعد {nf(d.onTime)}</div>
      <Table rows={d.late} empty="لا توجد تقارير متأخرة" columns={[
        { h: 'المرشد', r: (x) => x.fullName }, { h: 'القسم', r: (x) => x.departmentName }, { h: 'الكلية', cls: 'small', r: (x) => x.facultyName },
        { h: 'عدد الطلاب', n: 1, r: (x) => nf(x.studentsCount) }, { h: 'آخر دخول', cls: 'small', r: (x) => ago(x.lastLoginAt) },
        { h: '', r: (x) => <button className="btn sm warn" onClick={() => remind([x.id])}>إرسال تذكير</button> }]} /></Card>}</Loader>
      : <Card>
        <div className="card-h toolbar">
          <input className="inp" placeholder="بحث بالعنوان أو المرسل" value={f.search} onChange={(e) => setF({ ...f, search: e.target.value })} />
          <Select value={f.type} onChange={(v) => setF({ ...f, type: v })} placeholder="كل الأنواع" options={Object.entries(REPORT_TYPES).map(([k, l]) => ({ value: k, label: l }))} />
          <Select value={f.status} onChange={(v) => setF({ ...f, status: v })} placeholder="كل الحالات" options={[['Draft', 'مسودة'], ['Pending', 'قيد الاعتماد'], ['Returned', 'معاد للتعديل'], ['Approved', 'معتمد'], ['Rejected', 'مرفوض']].map(([k, l]) => ({ value: k, label: l }))} />
          <Select value={f.period} onChange={(v) => setF({ ...f, period: v })} placeholder="كل الفترات" options={(q.data?.periods || []).map((p) => ({ value: p, label: periodLabel(p) }))} />
          <span className="sp" />
          {canCreate && <button className="btn p" onClick={() => setForm({ mode: 'new' })}><Icon name="plus" /> تقرير جديد</button>}
        </div>
        <Loader q={q}>{(d) => <>
          <Table rows={d.items} empty={tab === 'todo' ? 'لا توجد تقارير بانتظار إجرائك' : 'لا توجد تقارير'} columns={[
            { h: 'التقرير', r: (r) => <><button className="inline-link" onClick={() => setOpenId(r.id)}>{r.title}</button>{r.version > 1 && <> <span className="tag acc">نسخة {r.version}</span></>}{r.attachmentsCount > 0 && <span className="muted"> <Icon name="clip" size={13} /></span>}</> },
            { h: 'النوع', r: (r) => REPORT_TYPES[r.reportType] },
            { h: 'المرسل', cls: 'small', r: (r) => <>{r.authorName}<div className="muted">{r.departmentName || r.facultyName || ''}</div></> },
            { h: 'الفترة', cls: 'small', r: (r) => periodLabel(r.period) },
            { h: 'الحالة', r: (r) => { const [l, t] = reportStatus(r); return <Pill tone={t}>{l}</Pill>; } },
            { h: 'تاريخ الإرسال', cls: 'small', r: (r) => fmtDate(r.submittedAt) },
            { h: '', r: (r) => r.canReview ? <button className="btn sm p" onClick={() => setOpenId(r.id)}>مراجعة</button> : null }]} />
          <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></>}</Loader>
      </Card>}
    {openId && <ReportView id={openId} onClose={() => setOpenId(null)} onChanged={() => q.reload()} onEdit={(id) => { setOpenId(null); setForm({ mode: 'edit', id }); }}
      onRevised={(id) => { setOpenId(null); setForm({ mode: 'edit', id }); }} />}
    {form && <ReportForm {...form} onClose={() => setForm(null)} onSaved={() => { setForm(null); setTab('mine'); q.reload(); }} />}
  </>;
}

function ReportView({ id, onClose, onChanged, onEdit, onRevised }) {
  const q = useApi(`/reports/${id}`);
  const [note, setNote] = useState('');
  const [run, busy] = useAction();
  const toast = useToast();
  const act = async (fn, msg) => { const r = await run(fn, msg); if (r) { onChanged(); onClose(); } return r; };
  return <Loader q={q}>{(d) => {
    const r = d.report; const [sl, st] = reportStatus(r);
    const lvls = []; for (let i = d.authorLevel; i <= 4; i++) lvls.push(i);
    const steps = lvls.map((i) => {
      let s = '';
      if (r.status === 'Draft') s = i === d.authorLevel ? 'cur' : '';
      else if (i === d.authorLevel || r.status === 'Approved' || i < r.stage) s = 'done';
      else if (i === r.stage) s = r.status === 'Returned' || r.status === 'Rejected' ? 'ret' : 'cur';
      return { n: i, label: STAGES[i], state: s };
    });
    const onTime = r.reportType === 'Monthly' && r.submittedAt ? new Date(r.submittedAt) <= new Date(r.deadlineUtc) : null;
    const needNote = (fn) => note.trim() ? fn() : toast('اكتب الملاحظات أولًا حتى يعرف المرسل المطلوب');
    return <Modal wide title={r.title} onClose={onClose} head={<Pill tone={st}>{sl}</Pill>} footer={<>
      {d.canReview && <><button className="btn ok" disabled={busy} onClick={() => act(() => post(`/reports/${id}/approve`, { note }), 'تم اعتماد التقرير')}><Icon name="check" /> {r.stage < 4 ? `اعتماد ورفع إلى ${STAGES[r.stage + 1]}` : 'اعتماد نهائي'}</button>
        <button className="btn warn" onClick={() => needNote(() => act(() => post(`/reports/${id}/return`, { note }), 'تمت إعادة التقرير للمرسل'))}>إعادة للتعديل</button>
        <button className="btn bad" onClick={() => needNote(() => act(() => post(`/reports/${id}/reject`, { note }), 'تم رفض التقرير'))}>رفض</button></>}
      {d.canEdit && <><button className="btn p" onClick={() => onEdit(id)}>تعديل</button><button className="btn" onClick={() => act(() => post(`/reports/${id}/submit`), 'تم إرسال التقرير')}><Icon name="send" /> إرسال</button></>}
      {d.canDelete && <button className="btn bad" onClick={() => act(() => del(`/reports/${id}`), 'تم حذف المسودة')}>حذف المسودة</button>}
      {d.canRevise && <button className="btn" onClick={async () => { const x = await run(() => post(`/reports/${id}/revise`)); if (x) { onChanged(); onRevised(x.id); } }}>إصدار نسخة معدلة</button>}
      <button className="btn" onClick={onClose}>إغلاق</button></>}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <Steps steps={steps} />
        {r.status === 'Returned' && <div className="note warn"><b>أُعيد للتعديل:</b> {r.returnNote}</div>}
        {r.status === 'Rejected' && <div className="note warn"><b>سبب الرفض:</b> {r.rejectNote}</div>}
        {r.parentReportId && <div className="note">هذه نسخة معدلة من تقرير معتمد سابق (رقم {r.parentReportId})، والنسخة الأصلية محفوظة في السجل.</div>}
        {d.children.length > 0 && <div className="note">صدرت نسخة معدلة من هذا التقرير (الإصدار {d.children.map((c) => c.version).join('، ')}).</div>}
        <div className="grid g2">
          <Card title="بيانات التقرير"><div className="card-b"><dl className="dl">
            <dt>النوع</dt><dd>{REPORT_TYPES[r.reportType]}</dd><dt>الفترة</dt><dd>{periodLabel(r.period)}</dd>
            <dt>المرسل</dt><dd>{r.authorName}</dd><dt>الكلية</dt><dd>{r.facultyName || '—'}</dd>{r.departmentName && <><dt>القسم</dt><dd>{r.departmentName}</dd></>}
            <dt>تاريخ الإرسال</dt><dd>{fmtDT(r.submittedAt)} {onTime === true && <Pill tone="ok">في الموعد</Pill>}{onTime === false && <Pill tone="warn">بعد الموعد</Pill>}</dd>
            <dt>الإصدار</dt><dd className="num">{r.version}</dd></dl></div></Card>
          <Card title="الأرقام"><div className="card-b"><div className="kpis" style={{ gridTemplateColumns: 'repeat(2,minmax(0,1fr))' }}>
            {NUMS.map(([k, l]) => <Kpi key={k} label={l} value={nf(r[k])} />)}</div></div></Card>
        </div>
        {TEXTS.map(([k, l]) => <Card key={k} title={l}><div className="card-b msgbody">{r[k] || '—'}</div></Card>)}
        {d.attachments.length > 0 && <Card title="المرفقات"><div className="card-b">{d.attachments.map((x) => <button key={x.id} className="att" style={{ cursor: 'pointer' }} onClick={() => run(() => downloadAttachment(x.id, x.fileName))}><Icon name="clip" size={14} />{x.fileName} <span className="muted num">{Math.ceil(x.sizeBytes / 1024)} ك.ب</span></button>)}</div></Card>}
        <Card title="مسار التقرير"><div className="card-b"><Timeline items={d.history} /></div></Card>
        {d.canReview && <Field label="ملاحظات المراجعة" hint="مطلوبة عند الإعادة أو الرفض، واختيارية عند الاعتماد"><textarea className="inp" value={note} onChange={(e) => setNote(e.target.value)} /></Field>}
      </div>
    </Modal>;
  }}</Loader>;
}

function ReportForm({ mode, id, onClose, onSaved }) {
  const a = useAuth();
  const prev = a.session?.periods?.previous;
  const [f, setF] = useState(null);
  const [atts, setAtts] = useState([]);
  const [run, busy] = useAction();
  const toast = useToast();
  const types = a.role === 'ADV' ? ADV_REPORT_TYPES : Object.keys(REPORT_TYPES);

  useEffect(() => {
    (async () => {
      if (mode === 'edit') {
        const d = await get(`/reports/${id}`);
        const r = d.report;
        setF({ reportType: r.reportType, period: r.period, title: r.title, ...Object.fromEntries(NUMS.map(([k]) => [k, r[k]])), ...Object.fromEntries(TEXTS.map(([k]) => [k, r[k] || ''])) });
        setAtts(d.attachments.map((x) => ({ id: x.id, fileName: x.fileName, existing: true })));
      } else {
        const base = { reportType: 'Monthly', period: prev, title: `التقرير الشهري – ${periodLabel(prev)}`, ...Object.fromEntries(NUMS.map(([k]) => [k, 0])), ...Object.fromEntries(TEXTS.map(([k]) => [k, ''])) };
        if (a.role === 'ADV') { try { const p = await get('/reports/prefill', { period: prev }); Object.assign(base, p.values); } catch { /* */ } }
        setF(base);
      }
    })().catch((e) => toast(e.message));
  }, [mode, id]); // eslint-disable-line

  const collect = async () => {
    const p = await run(() => get('/reports/prefill', { period: f.period }));
    if (p) { setF({ ...f, ...Object.fromEntries(NUMS.map(([k]) => [k, p.values?.[k] ?? 0])) }); toast(p.source === 'sessions' ? 'تمت التعبئة من سجل الجلسات' : `تم تجميع أرقام ${nf(p.count)} تقرير`); }
  };
  const onFiles = async (e) => {
    for (const file of [...e.target.files]) {
      const r = await run(() => uploadFile(file));
      if (r) setAtts((x) => [...x, { id: r.id, fileName: r.fileName }]);
    }
    e.target.value = '';
  };
  const save = (submit) => {
    if (submit && !f.activities.trim()) { toast('اكتب الأنشطة والإنجازات قبل الإرسال'); return; }
    const body = { ...f, ...Object.fromEntries(NUMS.map(([k]) => [k, +f[k] || 0])), attachmentIds: atts.filter((x) => !x.existing).map((x) => x.id), submit };
    run(() => (mode === 'edit' ? put(`/reports/${id}`, body) : post('/reports', body)), submit ? 'تم إرسال التقرير' : 'تم حفظ المسودة').then((r) => r && onSaved());
  };

  return <Modal wide title={mode === 'edit' ? 'تعديل التقرير' : 'تقرير جديد'} onClose={onClose}
    footer={f && <><button className="btn p" disabled={busy} onClick={() => save(true)}><Icon name="send" /> حفظ وإرسال</button><button className="btn" disabled={busy} onClick={() => save(false)}>حفظ كمسودة</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    {!f ? <div className="spinner">جارٍ التحميل…</div> : <div className="form">
      <Field label="نوع التقرير"><select className="inp" value={f.reportType} onChange={(e) => setF({ ...f, reportType: e.target.value })}>{types.map((t) => <option key={t} value={t}>{REPORT_TYPES[t]}</option>)}</select></Field>
      <Field label="الفترة (الشهر)"><input className="inp" type="month" value={f.period} onChange={(e) => setF({ ...f, period: e.target.value, title: f.title.startsWith('التقرير الشهري') ? `التقرير الشهري – ${periodLabel(e.target.value)}` : f.title })} /></Field>
      <Field label="عنوان التقرير" full><input className="inp" value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} /></Field>
      <div className="full row"><button type="button" className="btn" onClick={collect}>{a.role === 'ADV' ? 'تعبئة الأرقام من سجل جلساتي' : 'تجميع الأرقام من تقارير المرشدين'}</button>
        <span className="small muted">{a.role === 'ADV' ? 'تُحسب أعداد الجلسات والطلاب من الجلسات المسجلة في نفس الشهر.' : 'يجمع أرقام تقارير المرشدين المرسلة عن نفس الفترة داخل نطاقك.'}</span></div>
      {NUMS.map(([k, l]) => <Field key={k} label={l}><input className="inp num" type="number" min="0" value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} /></Field>)}
      {TEXTS.map(([k, l]) => <Field key={k} label={l} full><textarea className="inp" value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} /></Field>)}
      <div className="f full">المرفقات<input className="inp" type="file" multiple onChange={onFiles} />
        <div>{atts.map((x) => <span key={x.id} className="att"><Icon name="clip" size={14} />{x.fileName}{!x.existing && <button className="inline-link" aria-label="إزالة" onClick={() => setAtts(atts.filter((y) => y.id !== x.id))}>×</button>}</span>)}</div></div>
    </div>}
  </Modal>;
}
