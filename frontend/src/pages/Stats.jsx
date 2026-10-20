import { useState } from 'react';
import { downloadCsv } from '../api';
import { scopeKind, useAuth } from '../auth';
import { Card, Icon, Loader, Select, Table, useApi } from '../components/ui';
import { fmtDT, fmtDate, nf } from '../labels';

const REPORTS = [['distribution', 'تقرير توزيع الطلاب على المرشدين'], ['load', 'تقرير العبء الإرشادي لكل مرشد'], ['submissions', 'تقرير التقارير المرسلة والمتأخرة'],
  ['units', 'تقرير أداء وحدات الإرشاد'], ['activity', 'تقرير نشاط المستخدمين'], ['faculty', 'تقرير إحصائي على مستوى الكلية'], ['university', 'تقرير إحصائي على مستوى الجامعة']];

export default function Stats() {
  const a = useAuth();
  const uni = scopeKind(a.role) === 'uni';
  const [key, setKey] = useState('distribution');
  const [fac, setFac] = useState('');
  const lk = useApi(uni ? '/lookups' : null);
  const q = useApi(`/stats/${key}`, { facultyId: key === 'faculty' && fac ? fac : undefined });
  const list = REPORTS.filter(([k]) => k !== 'university' || uni);

  return <div className="grid" style={{ gridTemplateColumns: 'minmax(0,260px) minmax(0,1fr)' }} id="statsGrid">
    <div className="card" style={{ alignSelf: 'start', padding: 8 }}><div className="folders">{list.map(([k, l]) => <button key={k} className={key === k ? 'on' : ''} onClick={() => setKey(k)}><span>{l}</span></button>)}</div></div>
    <Loader q={q}>{(d) => {
      const sums = d.columns.map((c) => (c.numeric && !c.label.includes('%') ? d.rows.reduce((s, r) => s + (Number(r[c.key]) || 0), 0) : null));
      const rows = d.rows.slice(0, 300);
      return <Card title={d.title} actions={<button className="btn sm" onClick={() => downloadCsv(`${d.title}.csv`, d.columns, d.rows.map((r) => Object.fromEntries(d.columns.map((c) => [c.key, c.key === 'lastActivity' ? fmtDT(r[c.key]) : r[c.key]]))))}><Icon name="dl" /> تصدير CSV</button>}>
        {key === 'faculty' && uni && <div className="card-b" style={{ borderBottom: '1px solid var(--line)' }}><Select value={fac} onChange={setFac} placeholder="الكلية الأولى" style={{ maxWidth: 320 }} options={(lk.data?.faculties || []).map((f) => ({ value: f.id, label: f.name }))} /></div>}
        <div className="card-b small muted" style={{ paddingBottom: 0 }}>{nf(d.rows.length)} صف · تاريخ الإصدار {fmtDate(d.generatedAt)}</div>
        <Table rows={sums.some((x) => x != null) && rows.length ? [...rows, { __total: true }] : rows} rowKey={(r, i) => i}
          columns={d.columns.map((c, i) => ({ h: c.label, n: c.numeric, r: (r) => (r.__total ? <b>{i === 0 ? 'الإجمالي' : sums[i] != null ? nf(sums[i]) : ''}</b>
            : c.key === 'lastActivity' ? fmtDT(r[c.key]) : c.numeric ? nf(r[c.key]) : r[c.key]) }))} />
        {d.rows.length > 300 && <div className="small muted" style={{ padding: '10px 16px' }}>يعرض أول 300 صف. الملف المُصدَّر يحتوي على جميع الصفوف.</div>}
      </Card>;
    }}</Loader>
  </div>;
}
