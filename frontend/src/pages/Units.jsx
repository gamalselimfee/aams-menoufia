import { useEffect, useState } from 'react';
import { post, put } from '../api';
import { useAuth } from '../auth';
import { Card, Checks, Field, Icon, Kpi, Loader, MeterRow, Modal, Pill, Select, Table, Tabs, Tag, useAction, useApi } from '../components/ui';
import { ROLE_NAMES, fmtDate, nf, periodLabel, reportStatus, roleList, toneRate } from '../labels';

export default function Units() {
  const a = useAuth();
  const uni = ['ADM', 'UAU', 'UAM'].includes(a.role);
  const lk = useApi(uni ? '/lookups' : null);
  const [fac, setFac] = useState(uni ? '' : a.user.facultyId);
  useEffect(() => { if (uni && !fac && lk.data?.faculties?.length) setFac(lk.data.faculties[0].id); }, [uni, fac, lk.data]);
  const q = useApi(fac ? `/units/${fac}` : null);
  const [tab, setTab] = useState('members');
  const [modal, setModal] = useState(null);
  const [run] = useAction();
  const full = a.can('units', 2);
  const remind = (id) => run(() => post('/reports/remind', { advisorIds: [id] }), 'تم إرسال التذكير');

  return <>
    {uni && <div className="toolbar"><span className="small muted">الكلية</span>
      <Select value={fac} onChange={setFac} options={(lk.data?.faculties || []).map((f) => ({ value: f.id, label: f.name }))} style={{ maxWidth: 320 }} /></div>}
    <Loader q={q}>{(d) => <>
      <Card title={`بيانات وحدة الإرشاد – ${d.faculty.name}`} actions={full ? <button className="btn sm" onClick={() => setModal('info')}>تعديل البيانات</button> : null}>
        <div className="card-b">
          <div className="kpis">
            <Kpi label="أعضاء الوحدة" value={nf(d.members.length)} /><Kpi label="منسقو الأقسام" value={nf(d.coordinators.length)} />
            <Kpi label="المرشدون" value={nf(d.advisors.length)} />
            <Kpi label={`الالتزام بتقارير ${periodLabel(d.period)}`} value={`${d.compliance.rate}%`} tone={d.compliance.rate >= 90 ? 'good' : 'hl'} />
          </div>
          <dl className="dl" style={{ marginTop: 14 }}>
            <dt>مدير الوحدة</dt><dd>{d.members.find((m) => roleList(m.roles).includes('FAU'))?.fullName || '—'}</dd>
            <dt>البريد الإلكتروني</dt><dd dir="ltr" style={{ textAlign: 'right' }}>{d.faculty.unitEmail || '—'}</dd>
            <dt>الهاتف</dt><dd className="num">{d.faculty.unitPhone || '—'}</dd><dt>المقر</dt><dd>{d.faculty.unitLocation || '—'}</dd>
            <dt>تاريخ التشكيل</dt><dd>{fmtDate(d.faculty.unitFormedOn)}</dd></dl>
        </div></Card>
      <Tabs value={tab} onChange={setTab} items={[['members', 'الأعضاء'], ['committees', 'اللجان', d.committees.length], ['decisions', 'القرارات', d.decisions.length], ['advisors', 'متابعة المرشدين'], ['reports', 'متابعة التقارير']]} />
      {tab === 'members' && <div className="grid g2">
        <Card title="أعضاء الوحدة" actions={full ? <button className="btn sm" onClick={() => setModal('member')}><Icon name="plus" /> إضافة عضو</button> : null}>
          <Table rows={d.members} columns={[{ h: 'الاسم', r: (u) => u.fullName }, { h: 'الصفة', r: (u) => roleList(u.roles).map((r) => <Tag key={r} acc={r === 'FAU'}>{ROLE_NAMES[r]}</Tag>) }, { h: 'البريد', cls: 'small', r: (u) => <span dir="ltr">{u.email}</span> }]} /></Card>
        <Card title="منسقو الأقسام"><Table rows={d.coordinators} columns={[{ h: 'المنسق', r: (u) => u.fullName }, { h: 'القسم', r: (u) => u.departmentName }]} /></Card>
      </div>}
      {tab === 'committees' && <Card title="اللجان" actions={full ? <button className="btn sm" onClick={() => setModal('committee')}><Icon name="plus" /> لجنة جديدة</button> : null}>
        {d.committees.length ? <div className="list">{d.committees.map((c) => <div className="li" key={c.id}><div className="grow"><div className="ttl">{c.name}</div><div className="small">{c.mandate}</div>
          <div style={{ marginTop: 4 }}>{(c.members || '').split('، ').filter(Boolean).map((m) => <Tag key={m}>{m}</Tag>)}</div></div></div>)}</div> : <div className="empty">لا توجد لجان</div>}</Card>}
      {tab === 'decisions' && <Card title="قرارات الوحدة" actions={full ? <button className="btn sm" onClick={() => setModal('decision')}><Icon name="plus" /> تسجيل قرار</button> : null}>
        {d.decisions.length ? <div className="list">{d.decisions.map((x, i) => <div className="li" key={x.id}><span className="tag acc num">{nf(d.decisions.length - i)}</span>
          <div className="grow"><div>{x.text}</div><div className="small muted">{fmtDate(x.decidedOn)} · {x.createdByName}</div></div></div>)}</div> : <div className="empty">لا توجد قرارات</div>}</Card>}
      {tab === 'advisors' && <Card title={`متابعة المرشدين – ${periodLabel(d.period)}`}><Table rows={d.advisors} columns={[
        { h: 'المرشد', r: (x) => x.fullName }, { h: 'القسم', cls: 'small', r: (x) => x.departmentName },
        { h: 'العبء', r: (x) => <MeterRow value={x.studentsCount} max={x.maxLoad} label={`${nf(x.studentsCount)}/${nf(x.maxLoad)}`} /> },
        { h: 'جلسات الشهر الحالي', n: 1, r: (x) => nf(x.sessionsThisMonth) },
        { h: 'التقرير الشهري', r: (x) => x.reportId ? (() => { const [l, t] = reportStatus({ status: x.reportStatus, stage: x.reportStage }); return <Pill tone={t}>{l}</Pill>; })() : x.late ? <Pill tone="bad">متأخر</Pill> : <Pill>لم يُرسل</Pill> },
        { h: '', r: (x) => x.late ? <button className="btn sm warn" onClick={() => remind(x.id)}>تذكير</button> : null }]} /></Card>}
      {tab === 'reports' && <Card title="متابعة التقارير حسب القسم"><Table rows={d.departments} columns={[
        { h: 'القسم', r: (x) => x.name }, { h: 'المرشدون', n: 1, r: (x) => nf(x.compliance.total) }, { h: 'أرسلوا', n: 1, r: (x) => nf(x.compliance.submitted) },
        { h: 'في الموعد', n: 1, r: (x) => nf(x.compliance.onTime) }, { h: 'متأخر', n: 1, r: (x) => nf(x.compliance.late) },
        { h: 'نسبة الالتزام', r: (x) => <MeterRow value={x.compliance.rate} max={100} tone={toneRate(x.compliance.rate)} label={`${x.compliance.rate}%`} /> },
        { h: 'التقرير المجمع للقسم', r: (x) => x.consolidatedStatus ? (() => { const [l, t] = reportStatus({ status: x.consolidatedStatus, stage: x.consolidatedStage }); return <Pill tone={t}>{l}</Pill>; })() : <Pill>لم يُرفع</Pill> }]} /></Card>}
      {modal === 'info' && <InfoModal f={d.faculty} onClose={() => setModal(null)} onSaved={() => { setModal(null); q.reload(); }} />}
      {modal === 'member' && <MemberModal fac={fac} onClose={() => setModal(null)} onSaved={() => { setModal(null); q.reload(); }} />}
      {modal === 'committee' && <CommitteeModal fac={fac} people={[...d.members, ...d.coordinators]} onClose={() => setModal(null)} onSaved={() => { setModal(null); q.reload(); }} />}
      {modal === 'decision' && <DecisionModal fac={fac} onClose={() => setModal(null)} onSaved={() => { setModal(null); q.reload(); }} />}
    </>}</Loader>
  </>;
}

function InfoModal({ f, onClose, onSaved }) {
  const [x, setX] = useState({ unitEmail: f.unitEmail || '', unitPhone: f.unitPhone || '', unitLocation: f.unitLocation || '', unitFormedOn: f.unitFormedOn?.slice(0, 10) || '' });
  const [run, busy] = useAction();
  return <Modal title="بيانات وحدة الإرشاد" onClose={onClose} footer={<><button className="btn p" disabled={busy} onClick={() => run(() => put(`/units/${f.id}`, { ...x, unitFormedOn: x.unitFormedOn || null }), 'تم الحفظ').then((r) => r && onSaved())}>حفظ</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form">
      <Field label="البريد الإلكتروني"><input className="inp" dir="ltr" value={x.unitEmail} onChange={(e) => setX({ ...x, unitEmail: e.target.value })} /></Field>
      <Field label="الهاتف"><input className="inp" dir="ltr" value={x.unitPhone} onChange={(e) => setX({ ...x, unitPhone: e.target.value })} /></Field>
      <Field label="المقر"><input className="inp" value={x.unitLocation} onChange={(e) => setX({ ...x, unitLocation: e.target.value })} /></Field>
      <Field label="تاريخ التشكيل"><input className="inp" type="date" value={x.unitFormedOn} onChange={(e) => setX({ ...x, unitFormedOn: e.target.value })} /></Field>
    </div></Modal>;
}

function MemberModal({ fac, onClose, onSaved }) {
  const q = useApi(`/units/${fac}/candidates`);
  const [id, setId] = useState('');
  const [run, busy] = useAction();
  return <Modal title="إضافة عضو لوحدة الإرشاد" onClose={onClose} footer={<><button className="btn p" disabled={busy || !id} onClick={() => run(() => post(`/units/${fac}/members`, { userId: +id }), 'تمت الإضافة').then((r) => r && onSaved())}>إضافة</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <Loader q={q}>{(rows) => <Field label="عضو هيئة التدريس" hint="يُضاف له دور «عضو وحدة الكلية» مع الاحتفاظ بأدواره الحالية">
      <Select value={id} onChange={setId} placeholder="— اختر —" options={rows.map((u) => ({ value: u.id, label: `${u.fullName}${u.departmentName ? ' – ' + u.departmentName : ''}` }))} /></Field>}</Loader>
  </Modal>;
}

function CommitteeModal({ fac, people, onClose, onSaved }) {
  const [x, setX] = useState({ name: '', mandate: '', memberIds: [] });
  const [run, busy] = useAction();
  return <Modal title="لجنة جديدة" onClose={onClose} footer={<><button className="btn p" disabled={busy || !x.name.trim()} onClick={() => run(() => post(`/units/${fac}/committees`, x), 'تم تشكيل اللجنة').then((r) => r && onSaved())}>حفظ</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form">
      <Field label="اسم اللجنة" full><input className="inp" value={x.name} onChange={(e) => setX({ ...x, name: e.target.value })} /></Field>
      <Field label="المهام" full><textarea className="inp" value={x.mandate} onChange={(e) => setX({ ...x, mandate: e.target.value })} /></Field>
      <div className="f full">الأعضاء<Checks items={people.map((p) => ({ value: p.id, label: p.fullName }))} value={x.memberIds} onChange={(v) => setX({ ...x, memberIds: v })} /></div>
    </div></Modal>;
}

function DecisionModal({ fac, onClose, onSaved }) {
  const [x, setX] = useState({ text: '', decidedOn: new Date().toISOString().slice(0, 10) });
  const [run, busy] = useAction();
  return <Modal title="تسجيل قرار" onClose={onClose} footer={<><button className="btn p" disabled={busy || !x.text.trim()} onClick={() => run(() => post(`/units/${fac}/decisions`, x), 'تم تسجيل القرار').then((r) => r && onSaved())}>حفظ</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form"><Field label="نص القرار" full><textarea className="inp" value={x.text} onChange={(e) => setX({ ...x, text: e.target.value })} /></Field>
      <Field label="تاريخ القرار"><input className="inp" type="date" value={x.decidedOn} onChange={(e) => setX({ ...x, decidedOn: e.target.value })} /></Field></div></Modal>;
}

