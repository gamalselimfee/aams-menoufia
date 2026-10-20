import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { post, put } from '../api';
import { useAuth } from '../auth';
import { Bars, Card, Icon, Loader, MeterRow, Pill, Table, Tabs, useAction, useApi } from '../components/ui';
import { fmtDate, nf, pct, periodLabel, reportStatus, toneRate } from '../labels';

export default function Central() {
  const a = useAuth();
  const [tab, setTab] = useState('compare');
  return <>
    <Tabs value={tab} onChange={setTab} items={[['compare', 'مقارنة الكليات'], ['kpi', 'مؤشرات الأداء KPI'], ['plans', 'متابعة تنفيذ الخطط'], ['upper', 'الرفع للإدارة العليا']]} />
    {tab === 'compare' && <Compare />}
    {tab === 'kpi' && <Kpis />}
    {tab === 'plans' && <Plans full={a.can('central', 2)} />}
    {tab === 'upper' && <Upper canCreate={['UAU', 'UAM'].includes(a.role) && a.can('central', 2)} />}
  </>;
}

function Compare() {
  const q = useApi('/central/compare');
  const short = (n) => n.replace('كلية ', '');
  return <Loader q={q}>{(d) => <>
    <Card title={`مقارنة الكليات – ${periodLabel(d.period)}`}><Table rows={d.faculties} columns={[
      { h: 'الكلية', r: (f) => f.name }, { h: 'الأقسام', n: 1, r: (f) => nf(f.departments) }, { h: 'المرشدون', n: 1, r: (f) => nf(f.advisors) },
      { h: 'الطلاب', n: 1, r: (f) => nf(f.students) }, { h: 'غير موزع', n: 1, r: (f) => f.unassigned ? <b style={{ color: 'var(--bad)' }}>{nf(f.unassigned)}</b> : '0' },
      { h: 'متوسط العبء', n: 1, r: (f) => nf(f.avgLoad) }, { h: 'متعثرون', n: 1, r: (f) => nf(f.atRisk) },
      { h: 'الالتزام بالتقارير', r: (f) => <MeterRow value={f.compliance.rate} max={100} tone={toneRate(f.compliance.rate)} label={`${f.compliance.rate}%`} /> },
      { h: 'متأخرون', n: 1, r: (f) => nf(f.compliance.late) }, { h: 'بانتظار الوحدة', n: 1, r: (f) => nf(f.pendingAtUnit) }]} /></Card>
    <div className="grid g2">
      <Card title="الطلاب حسب الكلية"><div className="card-b"><Bars items={d.faculties.map((f) => ({ l: short(f.name), v: f.students }))} /></div></Card>
      <Card title="الطلاب المتعثرون حسب الكلية"><div className="card-b"><Bars items={d.faculties.map((f) => ({ l: short(f.name), v: f.atRisk, t: 'warn' }))} /></div></Card>
    </div></>}</Loader>;
}

function Kpis() {
  const q = useApi('/central/kpis');
  return <Loader q={q}>{(d) => <Card title={`مؤشرات الأداء الرئيسية على مستوى الجامعة – ${periodLabel(d.period)}`}><Table rows={d.kpis} rowKey={(r) => r.label} columns={[
    { h: 'المؤشر', r: (k) => k.label }, { h: 'القيمة الحالية', r: (k) => <b className="num">{k.value}</b> }, { h: 'المستهدف', r: (k) => <span className="muted num">{k.target}</span> },
    { h: 'الحالة', r: (k) => k.achieved ? <Pill tone="ok">محقق</Pill> : <Pill tone="bad">غير محقق</Pill> }]} /></Card>}</Loader>;
}

function Plans({ full }) {
  const q = useApi('/central/plans');
  const [run] = useAction();
  const inc = (p) => run(() => put(`/central/plans/${p.id}`, { totalTasks: p.totalTasks, doneTasks: Math.min(p.totalTasks, p.doneTasks + 1) }), 'تم التحديث').then(q.reload);
  return <Loader q={q}>{(rows) => <Card title="متابعة تنفيذ خطط الإرشاد بالكليات"><Table rows={rows} columns={[
    { h: 'الكلية', r: (p) => p.facultyName }, { h: 'الخطة', r: (p) => p.title }, { h: 'الفصل', cls: 'small', r: (p) => p.termName || '—' },
    { h: 'المهام', n: 1, r: (p) => nf(p.totalTasks) }, { h: 'المنجز', n: 1, r: (p) => nf(p.doneTasks) },
    { h: 'نسبة التنفيذ', r: (p) => <MeterRow value={p.doneTasks} max={p.totalTasks} tone="ok" label={`${pct(p.doneTasks, p.totalTasks)}%`} /> },
    { h: '', r: (p) => full ? <button className="btn sm" disabled={p.doneTasks >= p.totalTasks} onClick={() => inc(p)}>+ مهمة منجزة</button> : null }]} /></Card>}</Loader>;
}

function Upper({ canCreate }) {
  const q = useApi('/central/upper-reports');
  const [run, busy] = useAction();
  const nav = useNavigate();
  const { session } = useAuth();
  return <Card title="التقارير المرفوعة للإدارة العليا للجامعة">
    <div className="card-b"><p style={{ margin: '0 0 12px' }}>يُعِد النظام تقرير مؤشرات أداء مجمعًا على مستوى الجامعة لفترة {periodLabel(session.periods.previous)} ويرفعه إلى نائب رئيس الجامعة لشئون التعليم والطلاب.</p>
      {canCreate && <button className="btn p" disabled={busy} onClick={() => run(() => post('/central/upper-report'), 'تم رفع التقرير للإدارة العليا').then((r) => { if (r) { q.reload(); nav(`/reports?id=${r.id}`); } })}><Icon name="send" /> إعداد ورفع تقرير {periodLabel(session.periods.previous)}</button>}</div>
    <Loader q={q}>{(rows) => <Table rows={rows} empty="لم تُرفع تقارير بعد" columns={[
      { h: 'التقرير', r: (r) => <button className="inline-link" onClick={() => nav(`/reports?id=${r.id}`)}>{r.title}</button> }, { h: 'أعده', r: (r) => r.authorName },
      { h: 'تاريخ الرفع', r: (r) => fmtDate(r.submittedAt) }, { h: 'الحالة', r: (r) => { const [l, t] = reportStatus(r); return <Pill tone={t}>{l}</Pill>; } }]} />}</Loader>
  </Card>;
}
