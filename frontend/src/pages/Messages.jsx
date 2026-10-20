import { useEffect, useMemo, useState } from 'react';
import { del, downloadAttachment, get, post, uploadFile } from '../api';
import { Avatar, Card, Field, Icon, Loader, Modal, Pager, Tag, useAction, useApi, useDebounced, useToast } from '../components/ui';
import { MESSAGE_KIND, ROLE_NAMES, ago, fmtDT, nf, roleList } from '../labels';

const FOLDERS = [['inbox', 'الوارد'], ['sent', 'الصادر'], ['drafts', 'المسودات'], ['circulars', 'التعميمات'], ['notes', 'ملاحظات داخلية'], ['archive', 'الأرشيف']];

export default function Messages() {
  const [folder, setFolder] = useState('inbox');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const ds = useDebounced(search);
  const q = useApi('/messages', { folder, search: ds, page, pageSize: 30 });
  const summary = useApi('/notifications/summary', null, [folder]);
  const [sel, setSel] = useState(null);
  const [compose, setCompose] = useState(null);
  useEffect(() => { setPage(1); setSel(null); }, [folder, ds]);
  const outgoing = folder === 'sent' || folder === 'drafts';

  return <div className="mail">
    <div className="card" style={{ padding: 10, alignSelf: 'start' }}>
      <button className="btn p" style={{ width: '100%', justifyContent: 'center', marginBottom: 10 }} onClick={() => setCompose({})}><Icon name="plus" /> رسالة جديدة</button>
      <div className="folders">{FOLDERS.map(([k, l]) => <button key={k} className={folder === k ? 'on' : ''} onClick={() => setFolder(k)}><span>{l}</span>
        {k === 'inbox' && summary.data?.inboxUnread ? <span className="num small">{nf(summary.data.inboxUnread)}</span> : null}</button>)}</div>
    </div>
    <Card>
      <div className="card-h"><input className="inp" style={{ maxWidth: 320 }} placeholder="بحث في الرسائل" value={search} onChange={(e) => setSearch(e.target.value)} /></div>
      <div className={sel ? 'split' : ''}>
        <div><Loader q={q}>{(d) => <>
          <div className="list">{d.items.length ? d.items.map((m) => {
            const unread = folder === 'inbox' && !m.myReadAt;
            const who = outgoing ? (m.recipientsCount > 1 ? `إلى: ${nf(m.recipientsCount)} مستلمين` : `إلى: ${m.firstRecipientName || '—'}`) : m.senderName;
            return <div key={m.id} className={`li click ${unread ? 'unread' : ''}`} style={sel === m.id ? { background: 'var(--primary-soft)' } : undefined}
              onClick={() => (m.isDraft ? setCompose({ draftId: m.id }) : setSel(m.id))}>
              <Avatar name={outgoing ? m.firstRecipientName : m.senderName} />
              <div className="grow"><div className="row" style={{ justifyContent: 'space-between', flexWrap: 'nowrap' }}><span className="ttl" style={{ whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{who}</span><span className="small muted num" style={{ whiteSpace: 'nowrap' }}>{ago(m.sentAt)}</span></div>
                <div className="small" style={{ fontWeight: unread ? 700 : 500 }}>{m.kind !== 'Message' && <><Tag acc={m.kind === 'Circular'}>{MESSAGE_KIND[m.kind]}</Tag> </>}{m.subject}{m.attachmentsCount > 0 && <span className="muted"> <Icon name="clip" size={12} /></span>}</div>
                <div className="small muted" style={{ whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{m.preview}</div></div></div>;
          }) : <div className="empty">لا توجد رسائل في هذا المجلد</div>}</div>
          <Pager page={d.page} pageSize={d.pageSize} total={d.total} onPage={setPage} /></>}</Loader></div>
        {sel && <div><MessageView id={sel} onClose={() => setSel(null)} onReply={(m) => setCompose({ reply: m })} onChanged={() => { q.reload(); summary.reload(); }} /></div>}
      </div>
    </Card>
    {compose && <Compose {...compose} onClose={() => setCompose(null)} onSent={(f) => { setCompose(null); setFolder(f); q.reload(); }} />}
  </div>;
}

function MessageView({ id, onClose, onReply, onChanged }) {
  const q = useApi(`/messages/${id}`);
  const [run] = useAction();
  useEffect(() => { if (q.data) onChanged(); /* eslint-disable-next-line */ }, [q.data]);
  return <Loader q={q}>{(d) => {
    const m = d.message;
    return <><div className="card-h"><h3>{m.subject}</h3><span className="sp" />
      <button className="btn sm" onClick={() => onReply(d)}>رد</button>
      <button className="btn sm" onClick={() => run(() => post(`/messages/${id}/archive`), d.archived ? 'أُعيدت الرسالة' : 'تمت الأرشفة').then(() => { onChanged(); onClose(); })}>{d.archived ? 'إلغاء الأرشفة' : 'أرشفة'}</button>
      <button className="btn sm" onClick={onClose}>إغلاق</button></div>
      <div className="card-b" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
        <div className="row"><Avatar name={m.senderName} /><div><b>{m.senderName}</b><div className="small muted">{fmtDT(m.sentAt)} · إلى: {d.recipients.length > 3 ? `${nf(d.recipients.length)} مستلمًا` : d.recipients.map((r) => r.fullName).join('، ')}</div></div>
          {m.kind !== 'Message' && <Tag acc>{MESSAGE_KIND[m.kind]}</Tag>}</div>
        <div className="msgbody">{m.body}</div>
        {d.attachments.length > 0 && <div>{d.attachments.map((x) => <button key={x.id} className="att" style={{ cursor: 'pointer' }} onClick={() => run(() => downloadAttachment(x.id, x.fileName))}><Icon name="clip" size={14} />{x.fileName} <span className="muted num">{Math.ceil(x.sizeBytes / 1024)} ك.ب</span></button>)}</div>}
        {d.isSender && d.recipients.length > 1 && <div className="small muted">قرأها {nf(d.recipients.filter((r) => r.readAt).length)} من {nf(d.recipients.length)}</div>}
      </div></>;
  }}</Loader>;
}

function Compose({ draftId, reply, onClose, onSent }) {
  const rec = useApi('/messages/recipients');
  const [f, setF] = useState({ kind: 'Message', recipientIds: [], groupKey: '', subject: '', body: '' });
  const [atts, setAtts] = useState([]);
  const [find, setFind] = useState('');
  const [run, busy] = useAction();
  const toast = useToast();

  useEffect(() => {
    if (draftId) get(`/messages/${draftId}`).then((d) => {
      setF({ kind: d.message.kind, recipientIds: d.recipients.map((r) => r.id), groupKey: '', subject: d.message.subject, body: d.message.body });
      setAtts(d.attachments.map((x) => ({ id: x.id, fileName: x.fileName })));
    }).catch((e) => toast(e.message));
    if (reply) {
      const m = reply.message;
      setF((x) => ({ ...x, recipientIds: [m.senderId], subject: m.subject.startsWith('رد:') ? m.subject : `رد: ${m.subject}`, body: `\n\n—— في ${fmtDT(m.sentAt)} كتب ${m.senderName}:\n${m.body}` }));
    }
  }, [draftId, reply]); // eslint-disable-line

  const groups = useMemo(() => {
    const g = {};
    (rec.data?.users || []).forEach((u) => { const r = roleList(u.roles).find((x) => x !== 'ADV') || roleList(u.roles)[0]; (g[ROLE_NAMES[r]] = g[ROLE_NAMES[r]] || []).push(u); });
    return g;
  }, [rec.data]);
  const allowedIds = new Set((rec.data?.users || []).map((u) => u.id));
  const selected = new Set(f.recipientIds);
  const toggle = (id, on) => { const n = new Set(selected); on ? n.add(id) : n.delete(id); setF({ ...f, recipientIds: [...n] }); };

  const onFiles = async (e) => {
    for (const file of [...e.target.files]) { const r = await run(() => uploadFile(file)); if (r) setAtts((x) => [...x, { id: r.id, fileName: r.fileName }]); }
    e.target.value = '';
  };
  const send = (isDraft) => {
    const ids = f.recipientIds.filter((id) => allowedIds.has(id));
    if (!isDraft && !ids.length && !f.groupKey && f.kind !== 'Note') { toast('اختر مستلمًا واحدًا على الأقل'); return; }
    run(() => post('/messages', { draftId: draftId || null, kind: f.kind, recipientIds: ids, groupKey: f.kind === 'Circular' ? f.groupKey || null : null, subject: f.subject, body: f.body, attachmentIds: atts.map((x) => x.id), isDraft, parentMessageId: reply?.message?.id || null }),
      isDraft ? 'تم حفظ المسودة' : 'تم الإرسال').then((r) => r && onSent(isDraft ? 'drafts' : 'sent'));
  };

  return <Modal wide title={reply ? 'رد على رسالة' : draftId ? 'متابعة مسودة' : 'رسالة جديدة'} onClose={onClose}
    footer={<><button className="btn p" disabled={busy} onClick={() => send(false)}><Icon name="send" /> إرسال</button><button className="btn" disabled={busy} onClick={() => send(true)}>حفظ كمسودة</button>
      {draftId && <button className="btn bad" onClick={() => run(() => del(`/messages/${draftId}`), 'تم حذف المسودة').then((r) => r && onSent('drafts'))}>حذف المسودة</button>}
      <button className="btn" onClick={onClose}>إلغاء</button></>}>
    <Loader q={rec}>{(r) => <div className="form">
      <Field label="نوع المراسلة"><select className="inp" value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value })}>
        <option value="Message">رسالة داخلية</option>{r.groups.length > 0 && <option value="Circular">تعميم</option>}<option value="Note">ملاحظة داخلية</option></select></Field>
      {f.kind === 'Circular' ? <Field label="إرسال إلى مجموعة"><select className="inp" value={f.groupKey} onChange={(e) => setF({ ...f, groupKey: e.target.value })}>
        <option value="">— بدون —</option>{r.groups.map((g) => <option key={g.key} value={g.key}>{g.name}</option>)}</select></Field> : <div />}
      <div className="f full">المستلمون <span className="h">{f.kind === 'Note' ? 'اترك القائمة فارغة لحفظ ملاحظة شخصية لك' : 'يظهر لك فقط من يحق لك مراسلتهم وفق التسلسل الإداري للمنظومة'}</span>
        <input className="inp" placeholder="بحث عن مستلم" value={find} onChange={(e) => setFind(e.target.value)} />
        <div style={{ maxHeight: 220, overflow: 'auto', border: '1px solid var(--line)', borderRadius: 8, padding: 10, display: 'flex', flexDirection: 'column', gap: 10 }}>
          {Object.keys(groups).length ? Object.entries(groups).map(([g, us]) => {
            const vis = us.filter((u) => !find || u.fullName.includes(find));
            if (!vis.length) return null;
            return <div key={g}><div className="small muted" style={{ marginBottom: 4 }}>{g}</div><div className="checks">{vis.map((u) => <label key={u.id}>
              <input type="checkbox" checked={selected.has(u.id)} onChange={(e) => toggle(u.id, e.target.checked)} />{u.fullName}
              <span className="muted small">({u.departmentName || u.facultyName?.replace('كلية ', '') || 'الجامعة'})</span></label>)}</div></div>;
          }) : <span className="muted">لا يوجد مستلمون متاحون</span>}
        </div>
        {f.recipientIds.length > 0 && <span className="small muted">تم اختيار {nf(f.recipientIds.length)} مستلم</span>}</div>
      <Field label="الموضوع" full><input className="inp" value={f.subject} onChange={(e) => setF({ ...f, subject: e.target.value })} /></Field>
      <Field label="نص الرسالة" full><textarea className="inp" style={{ minHeight: 160 }} value={f.body} onChange={(e) => setF({ ...f, body: e.target.value })} /></Field>
      <div className="f full">المرفقات<input className="inp" type="file" multiple onChange={onFiles} />
        <div>{atts.map((x) => <span key={x.id} className="att"><Icon name="clip" size={14} />{x.fileName}<button className="inline-link" aria-label="إزالة" onClick={() => setAtts(atts.filter((y) => y.id !== x.id))}>×</button></span>)}</div></div>
    </div>}</Loader>
  </Modal>;
}
