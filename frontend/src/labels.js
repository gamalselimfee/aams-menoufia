// النصوص والتسميات العربية وأدوات التنسيق
export const ROLE_NAMES = {
  ADM: 'مدير النظام', UAU: 'مدير الوحدة المركزية', UAM: 'عضو الوحدة المركزية', FAU: 'مدير وحدة الكلية',
  FAM: 'عضو وحدة الكلية', HOD: 'رئيس القسم', DCO: 'منسق القسم', ADV: 'المرشد الأكاديمي', STD: 'الطالب'
};
export const ROLE_CODES = Object.keys(ROLE_NAMES);
export const REPORT_TYPES = { Monthly: 'شهري', Semester: 'فصلي', Annual: 'سنوي', Achievement: 'إنجاز', Cases: 'حالات', Performance: 'أداء', KPI: 'مؤشرات أداء' };
export const ADV_REPORT_TYPES = ['Monthly', 'Semester', 'Annual', 'Cases'];
export const STAGES = { 1: 'المرشد الأكاديمي', 2: 'منسق القسم', 3: 'وحدة الإرشاد بالكلية', 4: 'الوحدة المركزية' };
export const LEVELS = ['المستوى الأول', 'المستوى الثاني', 'المستوى الثالث', 'المستوى الرابع', 'المستوى الخامس', 'المستوى السادس', 'المستوى السابع'];
export const PLAN_STATUS = {
  Draft: ['مسودة', ''], PendingHead: ['بانتظار رئيس القسم', 'info'], PendingUnit: ['بانتظار وحدة الإرشاد بالكلية', 'info'],
  Approved: ['معتمد ومُطبَّق', 'ok'], Returned: ['معاد للتعديل', 'warn']
};
export const MEETING_LEVEL = { Department: 'قسم', Faculty: 'كلية', University: 'مركزية' };
export const MEETING_STATUS = { Scheduled: ['مجدول', 'info'], Held: ['منعقد', 'ok'], Cancelled: ['ملغى', 'bad'] };
export const MESSAGE_KIND = { Message: 'رسالة', Circular: 'تعميم', Note: 'ملاحظة داخلية' };
export const SESSION_KIND = { Individual: 'فردية', Group: 'جماعية' };
export const SESSION_TOPICS = ['متابعة التحصيل الدراسي', 'التسجيل للفصل الدراسي', 'حالة تعثر أكاديمي', 'إرشاد مهني واختيار تخصص', 'مشكلة في الحضور', 'توجيه للأنشطة الطلابية', 'التهيئة للطلاب الجدد', 'أخرى'];
export const RANKS = ['أستاذ', 'أستاذ مساعد', 'مدرس', 'أستاذ متفرغ'];
export const MONTHS = ['يناير', 'فبراير', 'مارس', 'أبريل', 'مايو', 'يونيو', 'يوليو', 'أغسطس', 'سبتمبر', 'أكتوبر', 'نوفمبر', 'ديسمبر'];

export function reportStatus(r) {
  if (!r || !r.status) return ['لم يُرسل', ''];
  switch (r.status) {
    case 'Draft': return ['مسودة', ''];
    case 'Approved': return ['معتمد نهائيًا', 'ok'];
    case 'Rejected': return ['مرفوض', 'bad'];
    case 'Returned': return ['معاد للتعديل', 'warn'];
    default: return [`بانتظار ${STAGES[r.stage] || ''}`, 'info'];
  }
}

const LOC = 'ar-EG-u-nu-latn';
export const nf = (n) => new Intl.NumberFormat(LOC).format(n ?? 0);
export const pct = (a, b) => (b ? Math.round((a * 100) / b) : 0);
export const fmtDate = (t) => (t ? new Date(t).toLocaleDateString(LOC, { day: 'numeric', month: 'long', year: 'numeric' }) : '—');
export const fmtDT = (t) => (t ? new Date(t).toLocaleString(LOC, { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—');
export const fmtTime = (t) => (t ? new Date(t).toLocaleTimeString(LOC, { hour: '2-digit', minute: '2-digit' }) : '');
export function ago(t) {
  if (!t) return '—';
  const m = Math.round((Date.now() - new Date(t).getTime()) / 60000);
  if (m < 1) return 'الآن';
  if (m < 60) return `منذ ${m} دقيقة`;
  const h = Math.round(m / 60);
  if (h < 24) return `منذ ${h} ساعة`;
  const d = Math.round(h / 24);
  return d < 31 ? `منذ ${d} يوم` : fmtDate(t);
}
export function periodLabel(p) {
  if (!p) return '—';
  const [y, m] = p.split('-');
  return `${MONTHS[+m - 1]} ${y}`;
}
export function initials(name) {
  const p = String(name || '').replace(/^(أ\.د\.|أ\.م\.د\.|د\.|م\.|أ\.)\s*/, '').split(' ');
  return (p[0]?.[0] || '') + (p[1]?.[0] || '');
}
export const roleList = (codes) => String(codes || '').split(',').filter(Boolean);
export const toneRate = (v) => (v >= 90 ? 'ok' : v >= 70 ? 'warn' : 'bad');
export const toLocalInput = (d) => {
  const x = new Date(d.getTime() - d.getTimezoneOffset() * 60000);
  return x.toISOString().slice(0, 16);
};
export const todayStr = () => toLocalInput(new Date()).slice(0, 10);
