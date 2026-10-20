import { Link, useNavigate } from 'react-router-dom';
import { post } from '../api';
import { useAuth } from '../auth';
import { Avatar, Bars, Card, Empty, Icon, Kpi, Loader, MeterRow, Pill, Steps, Table, useAction, useApi } from '../components/ui';
import { LEVELS, MONTHS, STAGES, ago, fmtDate, fmtTime, nf, pct, periodLabel, reportStatus, toneRate } from '../labels';

function MeetingList({ items }) {
  const nav = useNavigate();
  if (!items?.length) return <Empty>لا توجد اجتماعات قادمة</Empty>;
  return <div className="list">{items.map((m) => {
    const d = new Date(m.startsAt);
    return <div className="li click" key={m.id} onClick={() => nav(`/meetings?id=${m.id}`)}>
      <div className="mini-cal"><b className="num">{d.getDate()}</b><small>{MONTHS[d.getMonth()]}</small></div>
      <div className="grow"><div className="ttl">{m.title}</div><div className="small muted">{fmtTime(m.startsAt)} · {m.location || '—'}</div></div></div>;
  })}</div>;
}

function TaskList({ items }) {
  if (!items?.length) return <Empty>لا توجد مهام مفتوحة</Empty>;
  return <div className="list">{items.map((t) => <div className="li" key={t.id}>
    <div className="grow"><div className="ttl">{t.text}</div><div className="small muted">من: {t.meetingTitle} · الاستحقاق {fmtDate(t.dueDate)}</div></div>
    {t.dueDate && new Date(t.dueDate) < new Date() ? <Pill tone="bad">متأخرة</Pill> : <Pill tone="info">مفتوحة</Pill>}</div>)}</div>;
}

function PendingList({ d }) {
  const nav = useNavigate();
  const rows = [
    ...d.pendingReports.map((r) => <div key={'r' + r.id} className="li click" onClick={() => nav(`/reports?id=${r.id}`)}>
      <div className="grow"><div className="ttl">{r.title}</div><div className="small muted">{r.authorName} · أُرسل {ago(r.submittedAt)}</div></div><Pill tone="info">تقرير</Pill></div>),
    ...d.pendingPlans.map((p) => <div key={'p' + p.id} className="li click" onClick={() => nav(`/distribution?plan=${p.id}`)}>
      <div className="grow"><div className="ttl">خطة {p.kind === 'Transfer' ? 'نقل' : 'توزيع'} – قسم {p.departmentName}</div><div className="small muted">{nf(p.itemsCount)} طالب · {ago(p.createdAt)}</div></div><Pill tone="pr">توزيع</Pill></div>)];
  if (!rows.length) return <Empty>لا توجد عناصر بانتظار إجرائك</Empty>;
  return <><div className="list">{rows}</div>
    {d.pendingReportsCount > d.pendingReports.length && <div style={{ padding: '10px 16px', borderTop: '1px solid var(--line)' }}><Link to="/reports?tab=todo">عرض كل التقارير ({nf(d.pendingReportsCount)})</Link></div>}</>;
}

function LateCard({ d, reload }) {
  const [run] = useAction();
  const remind = (ids) => run(() => post('/reports/remind', { advisorIds: ids }), 'تم إرسال التذكير').then(reload);
  return <Card title={`المتأخرون عن تقرير ${periodLabel(d.period)}`} actions={d.lateAdvisors.length ? <button className="btn sm" onClick={() => remind(null)}>تذكير الجميع</button> : null}>
    {!d.compliance.pastDeadline ? <Empty>لم يحن موعد التقرير بعد ({fmtDate(d.deadline)})</Empty>
      : d.lateAdvisors.length ? <div className="list">{d.lateAdvisors.map((a) => <div className="li" key={a.id}><Avatar name={a.fullName} />
        <div className="grow"><div className="ttl">{a.fullName}</div><div className="small muted">{a.departmentName} · {a.facultyName}</div></div>
        <button className="btn sm warn" onClick={() => remind([a.id])}>تذكير</button></div>)}</div>
        : <Empty>التزم جميع المرشدين برفع التقرير</Empty>}
  </Card>;
}

const compTone = (r) => (r >= 90 ? 'good' : 'hl');

export default function Dashboard() {
  const { role } = useAuth();
  const q = useApi('/dashboard', null, [role]);
  return <Loader q={q}>{(d) => {
    const pend = (d.pendingReportsCount || 0) + (d.pendingPlans?.length || 0);
    const banner = pend > 0 && <div className="note warn"><b>لديك {nf(pend)} {pend === 1 ? 'عنصر' : 'عناصر'} بانتظار إجرائك.</b> <Link to={d.pendingReportsCount ? '/reports?tab=todo' : '/distribution?tab=plans'}>عرض الآن</Link></div>;
    if (d.scope === 'adv') return <AdvisorDash d={d} />;
    if (d.scope === 'dept') return <>{banner}<DeptDash d={d} reload={q.reload} /></>;
    if (d.scope === 'fac') return <>{banner}<FacDash d={d} reload={q.reload} /></>;
    if (role === 'ADM') return <AdminDash d={d} />;
    return <>{banner}<UniDash d={d} /></>;
  }}</Loader>;
}

function AdvisorDash({ d }) {
  const nav = useNavigate();
  const x = d.extra;
  const rep = x.myReport;
  const [sl, sc] = rep ? reportStatus(rep) : ['لم يُرسل بعد', d.compliance.pastDeadline ? 'bad' : 'warn'];
  const total = d.students?.total || 0;
  return <>
    <div className="kpis">
      <Kpi label="طلابي" value={nf(total)} sub={`العبء الأقصى ${nf(x.profile?.maxLoad)} طالب`} />
      <Kpi label="طلاب متعثرون" value={nf(d.students?.atRisk || 0)} sub="معدل أقل من 2.0" tone={d.students?.atRisk ? 'alert' : ''} />
      <Kpi label="جلسات هذا الشهر" value={nf(x.sessions?.thisMonth || 0)} sub={`الإجمالي ${nf(x.sessions?.total || 0)}`} />
      <Kpi label="تقاريري" value={nf(x.reportsCount?.total || 0)} sub={`${nf(x.reportsCount?.approved || 0)} معتمد`} />
      <Kpi label="مهامي المفتوحة" value={nf(d.tasks.length)} sub="من الاجتماعات" />
    </div>
    <div className="grid g32">
      <Card title={`التقرير الشهري – ${periodLabel(d.period)}`}><div className="card-b" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
        <div className="row"><Pill tone={sc}>{sl}</Pill><span className="small muted">آخر موعد: {fmtDate(d.deadline)}</span></div>
        {rep ? <Steps steps={[1, 2, 3, 4].map((i) => ({ n: i, label: STAGES[i], state: i === 1 || rep.status === 'Approved' || i < rep.stage ? 'done' : i === rep.stage ? (rep.status === 'Returned' ? 'ret' : 'cur') : '' }))} />
          : <p className="muted" style={{ margin: 0 }}>لم ترسل تقرير هذه الفترة بعد. تُعبأ أعداد الجلسات تلقائيًا من سجل جلساتك.</p>}
        {rep?.status === 'Returned' && <div className="note warn"><b>ملاحظة المراجع:</b> {rep.returnNote}</div>}
        <div className="row">
          {rep ? <button className="btn" onClick={() => nav(`/reports?id=${rep.id}`)}>عرض التقرير</button> : <button className="btn p" onClick={() => nav('/reports?new=1')}><Icon name="plus" /> إنشاء التقرير الشهري</button>}
          <button className="btn" onClick={() => nav('/my-students?tab=sessions&new=1')}><Icon name="plus" /> تسجيل جلسة إرشادية</button>
        </div></div></Card>
      <Card title="طلابي حسب المستوى"><div className="card-b"><Bars items={x.byLevel.map((l) => ({ l: LEVELS[l.studyLevel - 1], v: l.n }))} /></div></Card>
    </div>
    <div className="grid g3">
      <Card title="الاجتماعات القادمة"><MeetingList items={d.meetings} /></Card>
      <Card title="مهامي"><TaskList items={d.tasks} /></Card>
      <Card title="طلاب يحتاجون متابعة" actions={<Link className="btn sm" to="/my-students">كل الطلاب</Link>}>
        {x.atRisk.length ? <div className="list">{x.atRisk.map((s) => <div className="li" key={s.id}><div className="grow"><div className="ttl">{s.fullName}</div><div className="small muted num">{s.studentCode} · {LEVELS[s.studyLevel - 1]}</div></div><Pill tone="bad">المعدل {s.gpa}</Pill></div>)}</div> : <Empty>لا يوجد طلاب متعثرون</Empty>}
      </Card>
    </div>
  </>;
}

function StatusStack({ rows }) {
  const g = { Approved: 0, Pending: 0, Returned: 0, Rejected: 0 };
  rows.forEach((r) => { if (g[r.status] != null) g[r.status] += r.n; });
  const t = Object.values(g).reduce((a, b) => a + b, 0) || 1;
  return <><div className="stack">
    <span style={{ width: `${(g.Approved * 100) / t}%`, background: 'var(--ok)' }} /><span style={{ width: `${(g.Pending * 100) / t}%`, background: 'var(--info)' }} />
    <span style={{ width: `${(g.Returned * 100) / t}%`, background: 'var(--warn)' }} /><span style={{ width: `${(g.Rejected * 100) / t}%`, background: 'var(--bad)' }} /></div>
    <div className="legend"><span><i style={{ background: 'var(--ok)' }} />معتمد {nf(g.Approved)}</span><span><i style={{ background: 'var(--info)' }} />قيد الاعتماد {nf(g.Pending)}</span>
      <span><i style={{ background: 'var(--warn)' }} />معاد {nf(g.Returned)}</span><span><i style={{ background: 'var(--bad)' }} />مرفوض {nf(g.Rejected)}</span></div></>;
}

function DeptDash({ d, reload }) {
  const { role } = useAuth();
  const c = d.compliance; const s = d.students || {};
  const maxL = Math.max(30, ...d.extra.advisors.map((a) => a.maxLoad));
  return <>
    <div className="kpis">
      <Kpi label="مرشدو القسم" value={nf(d.advisorsCount)} />
      <Kpi label="طلاب القسم" value={nf(s.total || 0)} />
      <Kpi label="طلاب غير موزعين" value={nf(s.unassigned || 0)} sub={s.unassigned ? 'بحاجة إلى خطة توزيع' : 'كل الطلاب موزعون'} tone={s.unassigned ? 'alert' : 'good'} />
      <Kpi label="الالتزام بالتقارير" value={`${c.rate}%`} sub={`${nf(c.submitted)} من ${nf(c.total)} مرشد`} tone={compTone(c.rate)} />
      <Kpi label="متأخرون" value={nf(c.late)} tone={c.late ? 'alert' : ''} />
    </div>
    {s.unassigned > 0 && role === 'DCO' && <div className="note">يوجد {nf(s.unassigned)} طالب غير موزع في القسم. <Link to="/distribution?create=1">إنشاء خطة توزيع</Link></div>}
    <div className="grid g32">
      <Card title="العبء الإرشادي لمرشدي القسم"><div className="card-b"><Bars items={d.extra.advisors.map((a) => ({ l: a.name, v: a.load, t: a.load > a.maxLoad ? 'bad' : '' }))} max={maxL} /><div className="legend"><span>المقياس حتى {nf(maxL)} طالب</span></div></div></Card>
      <Card title="بانتظار إجرائي"><PendingList d={d} /></Card>
    </div>
    <div className="grid g3">
      <Card title={`حالة تقارير ${periodLabel(d.period)}`}><div className="card-b"><StatusStack rows={d.extra.reportStatuses} /></div></Card>
      <LateCard d={d} reload={reload} />
      <Card title="الاجتماعات القادمة"><MeetingList items={d.meetings} /></Card>
    </div>
  </>;
}

function FacDash({ d, reload }) {
  const c = d.compliance; const s = d.students || {}; const plan = d.extra.plan;
  return <>
    <div className="kpis">
      <Kpi label="الأقسام" value={nf(d.extra.departments.length)} />
      <Kpi label="المرشدون" value={nf(d.advisorsCount)} />
      <Kpi label="الطلاب" value={nf(s.total || 0)} sub={`${nf(s.unassigned || 0)} غير موزع`} />
      <Kpi label="الالتزام بالتقارير" value={`${c.rate}%`} sub={periodLabel(d.period)} tone={compTone(c.rate)} />
      <Kpi label="بانتظار اعتماد الوحدة" value={nf(d.pendingReportsCount + d.pendingPlans.length)} tone={d.pendingReportsCount ? 'alert' : ''} />
      {plan && <Kpi label="إنجاز خطة الوحدة" value={`${pct(plan.doneTasks, plan.totalTasks)}%`} sub={`${nf(plan.doneTasks)} من ${nf(plan.totalTasks)} مهام`} />}
    </div>
    <div className="grid g32">
      <Card title="متابعة الأقسام"><Table rows={d.extra.departments} columns={[
        { h: 'القسم', r: (x) => x.name }, { h: 'المرشدون', n: 1, r: (x) => nf(x.advisors) }, { h: 'الطلاب', n: 1, r: (x) => nf(x.students) },
        { h: 'غير موزع', n: 1, r: (x) => x.unassigned ? <b style={{ color: 'var(--bad)' }}>{nf(x.unassigned)}</b> : '0' },
        { h: 'الالتزام بالتقارير', r: (x) => <MeterRow value={x.compliance.rate} max={100} tone={toneRate(x.compliance.rate)} label={`${x.compliance.rate}%`} /> },
        { h: 'متأخر', n: 1, r: (x) => nf(x.compliance.late) }]} /></Card>
      <Card title="بانتظار إجرائي"><PendingList d={d} /></Card>
    </div>
    <div className="grid g3">
      <LateCard d={d} reload={reload} />
      <Card title="الاجتماعات القادمة"><MeetingList items={d.meetings} /></Card>
      <Card title="مهامي"><TaskList items={d.tasks} /></Card>
    </div>
  </>;
}

function UniDash({ d }) {
  const fs = d.extra.faculties; const s = d.students || {}; const c = d.compliance;
  const short = (n) => n.replace('كلية ', '');
  return <>
    <div className="kpis">
      <Kpi label="الكليات المرتبطة" value={nf(fs.length)} sub={`${nf(fs.reduce((a, f) => a + f.departments, 0))} قسمًا`} />
      <Kpi label="المرشدون" value={nf(d.advisorsCount)} />
      <Kpi label="الطلاب" value={nf(s.total || 0)} sub={`${nf(s.unassigned || 0)} غير موزع`} />
      <Kpi label="متوسط العبء" value={nf(d.advisorsCount ? Math.round(((s.total || 0) - (s.unassigned || 0)) / d.advisorsCount) : 0)} sub="طالب لكل مرشد" />
      <Kpi label="الالتزام بالتقارير" value={`${c.rate}%`} sub={periodLabel(d.period)} tone={compTone(c.rate)} />
      <Kpi label="بانتظار الاعتماد المركزي" value={nf(d.pendingReportsCount)} tone={d.pendingReportsCount ? 'alert' : ''} />
    </div>
    <div className="grid g2">
      <Card title={`الالتزام برفع تقارير ${periodLabel(d.period)} حسب الكلية`} actions={<Link className="btn sm" to="/central">المقارنة التفصيلية</Link>}>
        <div className="card-b"><Bars items={fs.map((f) => ({ l: short(f.name), v: f.compliance.rate, t: toneRate(f.compliance.rate) }))} max={100} suffix="%" /></div></Card>
      <Card title="متوسط العبء الإرشادي حسب الكلية"><div className="card-b"><Bars items={fs.map((f) => ({ l: short(f.name), v: f.avgLoad, t: f.avgLoad > 30 ? 'bad' : 'acc' }))} max={35} /><div className="legend"><span>الحد المستهدف 30 طالبًا لكل مرشد</span></div></div></Card>
    </div>
    <div className="grid g3">
      <Card title="بانتظار إجرائي"><PendingList d={d} /></Card>
      <Card title="متابعة تنفيذ خطط الكليات"><div className="card-b"><Bars items={fs.map((f) => ({ l: short(f.name), v: f.planProgress ?? 0, t: 'ok' }))} max={100} suffix="%" /></div></Card>
      <Card title="الاجتماعات القادمة"><MeetingList items={d.meetings} /></Card>
    </div>
  </>;
}

function AdminDash({ d }) {
  const x = d.extra;
  return <>
    <div className="kpis">
      <Kpi label="إجمالي المستخدمين" value={nf(x.users?.total || 0)} sub={`${nf(x.users?.active || 0)} نشط`} />
      <Kpi label="حسابات موقوفة" value={nf((x.users?.total || 0) - (x.users?.active || 0))} />
      <Kpi label="الطلاب" value={nf(x.faculties?.students || 0)} />
      <Kpi label="عمليات الدخول اليوم" value={nf(x.activity?.loginsToday || 0)} />
      <Kpi label="أحداث التدقيق اليوم" value={nf(x.activity?.eventsToday || 0)} />
      <Kpi label="الكليات" value={nf(x.faculties?.faculties || 0)} sub={`${nf(x.faculties?.departments || 0)} قسمًا`} />
    </div>
    <div className="grid g2">
      <Card title="المستخدمون حسب الدور" actions={<Link className="btn sm" to="/users">إدارة المستخدمين</Link>}>
        <div className="card-b"><Bars items={x.byRole.filter((r) => r.n).map((r) => ({ l: r.nameAr, v: r.n }))} /></div></Card>
      <Card title="آخر العمليات" actions={<Link className="btn sm" to="/audit">سجل التدقيق</Link>}>
        <div className="list">{x.recentAudit.map((a, i) => <div className="li" key={i}><div className="grow"><div className="ttl small">{a.action} – {a.userName || 'النظام'}</div><div className="small muted">{a.details}</div></div><span className="small muted num" style={{ whiteSpace: 'nowrap' }}>{ago(a.createdAt)}</span></div>)}</div></Card>
    </div>
  </>;
}
