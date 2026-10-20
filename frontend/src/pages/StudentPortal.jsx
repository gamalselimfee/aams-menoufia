import { useAuth } from '../auth';
import { Avatar, Card, Icon, Loader, Pill, useApi } from '../components/ui';
import { LEVELS } from '../labels';

export default function StudentPortal() {
  const { logout } = useAuth();
  const q = useApi('/student/me');
  return <div style={{ maxWidth: 880, margin: '0 auto', padding: '28px 16px', display: 'flex', flexDirection: 'column', gap: 18 }}>
    <div className="row"><div className="seal" style={{ color: 'var(--accent)' }}>ج.م</div>
      <div><b style={{ fontSize: 17 }}>بوابة الطالب – الإرشاد الأكاديمي</b><div className="small muted">جامعة المنوفية</div></div>
      <span style={{ flex: 1 }} /><button className="btn" onClick={() => logout()}><Icon name="logout" /> خروج</button></div>
    <Loader q={q}>{(s) => <>
      <Card title="بياناتي"><div className="card-b"><dl className="dl">
        <dt>الاسم</dt><dd>{s.fullName}</dd><dt>الرقم الجامعي</dt><dd className="num">{s.studentCode}</dd>
        <dt>الكلية</dt><dd>{s.facultyName}</dd><dt>القسم</dt><dd>{s.departmentName}</dd>
        <dt>المستوى</dt><dd>{LEVELS[s.studyLevel - 1]}</dd><dt>حالة الحساب</dt><dd><Pill tone="pr">حساب وربط فقط</Pill></dd></dl></div></Card>
      <Card title="مرشدي الأكاديمي">{s.advisorId
        ? <div className="card-b" style={{ display: 'flex', gap: 16, alignItems: 'flex-start', flexWrap: 'wrap' }}><Avatar name={s.advisorName} size={56} />
          <dl className="dl" style={{ flex: 1 }}><dt>الاسم</dt><dd>{s.advisorName}</dd><dt>الدرجة العلمية</dt><dd>{s.academicRank}</dd>
            <dt>الساعات المكتبية</dt><dd>{s.officeHours || '—'}</dd><dt>المكتب</dt><dd>{s.officeLocation || '—'}</dd>
            <dt>البريد الإلكتروني</dt><dd dir="ltr" style={{ textAlign: 'right' }}>{s.advisorEmail}</dd></dl></div>
        : <div className="empty">لم يتم إسناد مرشد أكاديمي لك بعد. سيظهر هنا فور اعتماد التوزيع.</div>}</Card>
      <Card title="خدمات قادمة في المرحلة الثانية"><div className="card-b">
        <div className="row">{['حجز جلسة إرشادية', 'تقديم طلب', 'الاستبيانات', 'مراسلة المرشد', 'متابعة الخطة الدراسية'].map((x) => <span key={x} className="btn" style={{ opacity: 0.55, cursor: 'default' }}>{x}</span>)}</div>
        <p className="small muted" style={{ margin: '12px 0 0' }}>في المرحلة الأولى يقتصر حساب الطالب على البيانات الأساسية والربط بالمرشد الأكاديمي.</p></div></Card>
    </>}</Loader>
  </div>;
}
