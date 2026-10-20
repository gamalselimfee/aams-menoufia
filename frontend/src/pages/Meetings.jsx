import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { post, put } from '../api';
import { useAuth } from '../auth';
import { Card, Checks, Field, Icon, Kpi, Loader, Modal, Pill, Table, Tabs, Tag, useAction, useApi, useToast } from '../components/ui';
import { MEETING_LEVEL, MEETING_STATUS, MONTHS, ROLE_NAMES, fmtDT, fmtDate, fmtTime, nf, roleList } from '../labels';

export default function Meetings() {
  const a = useAuth();
  const [sp, setSp] = useSearchParams();
  const [tab, setTab] = useState('up');
  const q = useApi('/meetings', { tab: tab === 'up' ? 'upcoming' : 'past' });
  const [open, setOpen] = useState(sp.get('id') ? +sp.get('id') : null);
  const [create, setCreate] = useState(false);
  const [run] = useAction();
  return <>
    <Loader q={q}>{(d) => <div className="kpis">
      <Kpi label={tab === 'up' ? 'اجتماعات قادمة' : 'اجتماعات منعقدة وسابقة'} value={nf(d.items.length)} />
      <Kpi label="تكليفات مفتوحة في هذه الاجتماعات" value={nf(d.items.reduce((s, m) => s + m.openTasks, 0))} tone="hl" />
      <Kpi label="مهامي المفتوحة" value={nf(d.myTasks.length)} />
    </div>}</Loader>
    <Tabs value={tab} onChange={setTab} items={[['up', 'القادمة'], ['past', 'المنعقدة والأرشيف']]} />
    <div className="grid g32">
      <Card actions={a.can('meetings', 2) ? <button className="btn p" onClick={() => setCreate(true)}><Icon name="plus" /> إنشاء اجتماع</button> : null} title="الاجتماعات">
        <Loader q={q}>{(d) => d.items.length ? <div className="list">{d.items.map((m) => {
          const t = new Date(m.startsAt);
          return <div key={m.id} className="li click" onClick={() => setOpen(m.id)}>
            <div className="mini-cal"><b className="num">{t.getDate()}</b><small>{MONTHS[t.getMonth()]}</small></div>
            <div className="grow"><div className="ttl">{m.title}</div><div className="small muted">{fmtTime(m.startsAt)} · {m.location || '—'} · ينظمه {m.organizerName} · {nf(m.inviteesCount)} مدعو</div></div>
            <Tag>{MEETING_LEVEL[m.meetingLevel]}</Tag><Pill tone={MEETING_STATUS[m.status][1]}>{MEETING_STATUS[m.status][0]}</Pill></div>;
        })}</div> : <div className="empty">لا توجد اجتماعات</div>}</Loader></Card>
      <Card title="مهامي من الاجتماعات"><Loader q={q}>{(d) => d.myTasks.length ? <div className="list">{d.myTasks.map((t) => <div key={t.id} className="li">
        <div className="grow"><div className="ttl">{t.text}</div><div className="small muted">{t.meetingTitle} · {fmtDate(t.dueDate)}</div></div>
        <button className="btn sm warn" onClick={() => run(() => post(`/meetings/tasks/${t.id}/toggle`), 'تم تحديث التكليف').then(q.reload)}>تم الإنجاز</button></div>)}</div>
        : <div className="empty">لا توجد مهام مفتوحة</div>}</Loader></Card>
    </div>
    {open && <MeetingView id={open} onClose={() => { setOpen(null); if (sp.get('id')) setSp({}); }} onChanged={q.reload} />}
    {create && <MeetingForm onClose={() => setCreate(false)} onSaved={() => { setCreate(false); setTab('up'); q.reload(); }} />}
  </>;
}

function MeetingForm({ onClose, onSaved }) {
  const rec = useApi('/messages/recipients');
  const [f, setF] = useState({ title: '', startsAt: '', location: '', inviteeIds: [], agenda: '' });
  const [run, busy] = useAction();
  const toast = useToast();
  const save = () => {
    if (!f.title.trim() || !f.startsAt) { toast('اكتب العنوان وحدد الموعد'); return; }
    run(() => post('/meetings', { ...f, startsAt: new Date(f.startsAt).toISOString(), agenda: f.agenda.split('\n').map((x) => x.trim()).filter(Boolean) }), 'تم إنشاء الاجتماع وإرسال الدعوات').then((r) => r && onSaved());
  };
  return <Modal wide title="إنشاء اجتماع" onClose={onClose} footer={<><button className="btn p" disabled={busy} onClick={save}><Icon name="send" /> إنشاء وإرسال الدعوات</button><button className="btn" onClick={onClose}>إلغاء</button></>}>
    <div className="form">
      <Field label="عنوان الاجتماع" full><input className="inp" value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} /></Field>
      <Field label="الموعد"><input className="inp" type="datetime-local" value={f.startsAt} onChange={(e) => setF({ ...f, startsAt: e.target.value })} /></Field>
      <Field label="المكان أو رابط الاجتماع"><input className="inp" value={f.location} onChange={(e) => setF({ ...f, location: e.target.value })} placeholder="قاعة ... أو رابط اجتماع عن بُعد" /></Field>
      <div className="f full">المدعوون<Loader q={rec}>{(r) => <Checks items={r.users.map((u) => ({ value: u.id, label: `${u.fullName} (${ROLE_NAMES[roleList(u.roles)[0]]})` }))} value={f.inviteeIds} onChange={(v) => setF({ ...f, inviteeIds: v })} />}</Loader></div>
      <Field label="جدول الأعمال" hint="بند في كل سطر" full><textarea className="inp" value={f.agenda} onChange={(e) => setF({ ...f, agenda: e.target.value })} /></Field>
    </div>
  </Modal>;
}

function MeetingView({ id, onClose, onChanged }) {
  const q = useApi(`/meetings/${id}`);
  const [minutes, setMinutes] = useState(null);
  const [rec, setRec] = useState('');
  const [task, setTask] = useState({ text: '', assigneeId: '', dueDate: '' });
  const [run, busy] = useAction();
  const reload = () => { q.reload(); onChanged(); };
  return <Loader q={q}>{(d) => {
    const m = d.meeting; const org = d.isOrganizer;
    const min = minutes ?? m.minutes ?? '';
    return <Modal wide title={m.title} onClose={onClose} head={<Pill tone={MEETING_STATUS[m.status][1]}>{MEETING_STATUS[m.status][0]}</Pill>}
      footer={<>{org && <><button className="btn p" disabled={busy} onClick={() => run(() => put(`/meetings/${id}/minutes`, { minutes: min }), 'تم حفظ المحضر').then(reload)}>حفظ المحضر</button>
        {m.status === 'Scheduled' && <><button className="btn ok" onClick={() => run(async () => { await put(`/meetings/${id}/minutes`, { minutes: min }); await post(`/meetings/${id}/held`); }, 'تم تعليم الاجتماع كمنعقد').then(reload)}>تعليم كمنعقد</button>
          <button className="btn bad" onClick={() => run(() => post(`/meetings/${id}/cancel`), 'تم إلغاء الاجتماع').then(reload)}>إلغاء الاجتماع</button></>}</>}
        <button className="btn" onClick={onClose}>إغلاق</button></>}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <div className="grid g2">
          <Card title="بيانات الاجتماع"><div className="card-b"><dl className="dl"><dt>الموعد</dt><dd>{fmtDT(m.startsAt)}</dd><dt>المكان</dt><dd>{m.location || '—'}</dd>
            <dt>المستوى</dt><dd>{MEETING_LEVEL[m.meetingLevel]}</dd><dt>المنظم</dt><dd>{m.organizerName}</dd></dl></div></Card>
          <Card title={`المدعوون (${nf(d.invitees.length)})`}><div className="card-b" style={{ maxHeight: 170, overflow: 'auto' }}>{d.invitees.map((i) => <Tag key={i.id}>{i.fullName}</Tag>)}</div></Card>
        </div>
        <Card title="جدول الأعمال"><div className="card-b">{d.agenda.length ? <ol style={{ margin: 0, paddingInlineStart: 20 }}>{d.agenda.map((x) => <li key={x.id}>{x.text}</li>)}</ol> : <span className="muted">لا يوجد</span>}</div></Card>
        <Card title="المحضر"><div className="card-b">{org ? <textarea className="inp" value={min} onChange={(e) => setMinutes(e.target.value)} placeholder="اكتب محضر الاجتماع" /> : <div className="msgbody">{m.minutes || 'لم يُكتب المحضر بعد'}</div>}</div></Card>
        <Card title="التوصيات"><div className="card-b">
          {d.recommendations.length ? <ul style={{ margin: 0, paddingInlineStart: 20 }}>{d.recommendations.map((x) => <li key={x.id}>{x.text}</li>)}</ul> : <span className="muted">لا توجد توصيات</span>}
          {org && <div className="row" style={{ marginTop: 10 }}><input className="inp" style={{ flex: 1 }} placeholder="توصية جديدة" value={rec} onChange={(e) => setRec(e.target.value)} />
            <button className="btn" disabled={!rec.trim()} onClick={() => run(() => post(`/meetings/${id}/recommendations`, { text: rec })).then((r) => { if (r) { setRec(''); q.reload(); } })}>إضافة</button></div>}
        </div></Card>
        <Card title="التكليفات والمتابعة">
          <Table rows={d.tasks} empty="لا توجد تكليفات" columns={[{ h: 'التكليف', r: (t) => t.text }, { h: 'المسؤول', r: (t) => t.assigneeName }, { h: 'الاستحقاق', cls: 'small', r: (t) => fmtDate(t.dueDate) },
            { h: 'الحالة', r: (t) => <button className={`btn sm ${t.isDone ? '' : 'warn'}`} onClick={() => run(() => post(`/meetings/tasks/${t.id}/toggle`), 'تم التحديث').then(reload)}>{t.isDone ? '✓ منجز' : 'مفتوح – تعليم كمنجز'}</button> }]} />
          {org && <div className="card-b row" style={{ borderTop: '1px solid var(--line)' }}>
            <input className="inp" style={{ flex: 2, minWidth: 180 }} placeholder="نص التكليف" value={task.text} onChange={(e) => setTask({ ...task, text: e.target.value })} />
            <select className="inp" style={{ flex: 1, minWidth: 150 }} value={task.assigneeId} onChange={(e) => setTask({ ...task, assigneeId: e.target.value })}>
              <option value="">— المسؤول —</option>{d.invitees.map((i) => <option key={i.id} value={i.id}>{i.fullName}</option>)}</select>
            <input className="inp" type="date" style={{ flex: '0 0 160px' }} value={task.dueDate} onChange={(e) => setTask({ ...task, dueDate: e.target.value })} />
            <button className="btn" disabled={!task.text.trim() || !task.assigneeId} onClick={() => run(() => post(`/meetings/${id}/tasks`, { text: task.text, assigneeId: +task.assigneeId, dueDate: task.dueDate || null }), 'تمت إضافة التكليف').then((r) => { if (r) { setTask({ text: '', assigneeId: '', dueDate: '' }); q.reload(); } })}>إضافة تكليف</button>
          </div>}
        </Card>
      </div>
    </Modal>;
  }}</Loader>;
}
