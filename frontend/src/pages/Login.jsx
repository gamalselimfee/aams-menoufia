import { useState } from 'react';
import { useAuth } from '../auth';
import { Icon, useToast } from '../components/ui';

export default function Login() {
  const { login } = useAuth();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [remember, setRemember] = useState(false);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);

  const submit = async (e) => {
    e.preventDefault();
    setErr(''); setBusy(true);
    try { await login(email.trim(), password, remember); }
    catch (ex) { setErr(ex.message); }
    finally { setBusy(false); }
  };

  return <div className="login">
    <section className="hero">
      <div className="row" style={{ gap: 14 }}>
        <div className="seal" style={{ width: 56, height: 56, fontSize: 22 }}>ج.م</div>
        <div><div style={{ fontSize: 13, color: 'var(--side-muted)' }}>جامعة المنوفية</div><div style={{ fontSize: 14 }}>الوحدة المركزية للإرشاد الأكاديمي</div></div>
      </div>
      <h1>منظومة الإرشاد الأكاديمي الإلكترونية</h1>
      <p>منصة موحدة تربط المرشد الأكاديمي بمنسق القسم ووحدة الإرشاد بالكلية والوحدة المركزية بالجامعة: توزيع الطلاب، رفع التقارير واعتمادها، المراسلات والاجتماعات، ولوحات المؤشرات.</p>
      <div className="chain">
        <div><b>1</b>المرشد الأكاديمي — يرفع التقرير الشهري</div>
        <div><b>2</b>منسق القسم — يراجع ويجمّع</div>
        <div><b>3</b>وحدة الإرشاد بالكلية — تعتمد وترفع</div>
        <div><b>4</b>الوحدة المركزية — تعتمد وترفع للإدارة العليا</div>
      </div>
      <div className="phases"><span className="on">المرحلة الأولى: المرشدون والوحدات</span><span>الثانية: خدمات الطلاب</span><span>الثالثة: التكامل مع ابن الهيثم</span><span>الرابعة: تطبيق الهاتف</span></div>
    </section>
    <section className="panel">
      <div><h2 style={{ fontSize: 22 }}>تسجيل الدخول</h2><p className="muted" style={{ margin: '4px 0 0' }}>استخدم البريد الجامعي وكلمة المرور.</p></div>
      <form className="form" style={{ gridTemplateColumns: 'minmax(0,1fr)' }} onSubmit={submit}>
        <label className="f">البريد الإلكتروني<input className="inp" type="email" dir="ltr" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} required placeholder="name@menofia.edu.eg" /></label>
        <label className="f">كلمة المرور<input className="inp" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required /></label>
        <label className="row small" style={{ fontWeight: 400 }}><input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} /> تذكرني على هذا الجهاز</label>
        {err && <div className="note warn">{err}</div>}
        <button className="btn p" type="submit" disabled={busy} style={{ justifyContent: 'center', padding: 11 }}>{busy ? 'جارٍ الدخول…' : 'دخول'}</button>
      </form>
      <p className="small muted" style={{ margin: 0 }}>نسيت كلمة المرور؟ تواصل مع مدير النظام بوحدة الإرشاد لإعادة تعيينها.</p>
    </section>
  </div>;
}

export function ForcePasswordChange() {
  const { changePassword, logout, user } = useAuth();
  const toast = useToast();
  const [cur, setCur] = useState('');
  const [pw, setPw] = useState('');
  const [pw2, setPw2] = useState('');
  const [err, setErr] = useState('');
  const submit = async (e) => {
    e.preventDefault(); setErr('');
    if (pw !== pw2) { setErr('كلمتا المرور غير متطابقتين'); return; }
    try { await changePassword(cur, pw); toast('تم تحديث كلمة المرور'); } catch (ex) { setErr(ex.message); }
  };
  return <div style={{ maxWidth: 460, margin: '60px auto', padding: '0 16px' }}>
    <div className="card"><div className="card-h"><h3>تعيين كلمة مرور جديدة</h3></div>
      <form className="card-b form" style={{ gridTemplateColumns: 'minmax(0,1fr)' }} onSubmit={submit}>
        <p style={{ margin: 0 }}>مرحبًا {user?.fullName}. يجب تغيير كلمة المرور المؤقتة قبل استخدام المنظومة.</p>
        <label className="f">كلمة المرور الحالية (المؤقتة)<input className="inp" type="password" value={cur} onChange={(e) => setCur(e.target.value)} required /></label>
        <label className="f">كلمة المرور الجديدة<span className="h">8 أحرف على الأقل وتحتوي على حروف وأرقام</span><input className="inp" type="password" autoComplete="new-password" value={pw} onChange={(e) => setPw(e.target.value)} required /></label>
        <label className="f">تأكيد كلمة المرور<input className="inp" type="password" autoComplete="new-password" value={pw2} onChange={(e) => setPw2(e.target.value)} required /></label>
        {err && <div className="note warn">{err}</div>}
        <div className="row"><button className="btn p" type="submit">حفظ والمتابعة</button><button type="button" className="btn" onClick={() => logout()}><Icon name="logout" /> خروج</button></div>
      </form>
    </div>
  </div>;
}
