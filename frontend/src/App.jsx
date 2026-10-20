import { lazy, Suspense } from 'react';
import { Navigate, Route, Routes } from 'react-router-dom';
import { useAuth } from './auth';
import Shell from './components/Shell';
import { Spinner } from './components/ui';
import Login, { ForcePasswordChange } from './pages/Login';
import StudentPortal from './pages/StudentPortal';

const Dashboard = lazy(() => import('./pages/Dashboard'));
const MyStudents = lazy(() => import('./pages/MyStudents'));
const Advisors = lazy(() => import('./pages/Advisors'));
const Distribution = lazy(() => import('./pages/Distribution'));
const Reports = lazy(() => import('./pages/Reports'));
const Messages = lazy(() => import('./pages/Messages'));
const Meetings = lazy(() => import('./pages/Meetings'));
const Units = lazy(() => import('./pages/Units'));
const Central = lazy(() => import('./pages/Central'));
const Stats = lazy(() => import('./pages/Stats'));
const Users = lazy(() => import('./pages/Users'));
const Permissions = lazy(() => import('./pages/AdminPages').then((m) => ({ default: m.Permissions })));
const Structure = lazy(() => import('./pages/AdminPages').then((m) => ({ default: m.Structure })));
const Audit = lazy(() => import('./pages/AdminPages').then((m) => ({ default: m.Audit })));
const Notifications = lazy(() => import('./pages/AdminPages').then((m) => ({ default: m.Notifications })));
const Profile = lazy(() => import('./pages/AdminPages').then((m) => ({ default: m.Profile })));

function Guard({ ok, children }) {
  if (!ok) return <div className="note warn">ليست لديك صلاحية الوصول إلى هذه الصفحة.</div>;
  return children;
}

export default function App() {
  const a = useAuth();
  if (!a.ready) return <Spinner text="جارٍ تحميل المنظومة…" />;
  if (!a.session) return <Login />;
  if (a.user?.mustChangePassword) return <ForcePasswordChange />;
  if (a.role === 'STD') return <StudentPortal />;

  return <Suspense fallback={<Spinner />}>
    <Routes>
      <Route element={<Shell />}>
        <Route index element={a.can('dashboard') ? <Dashboard /> : <Navigate to="/messages" replace />} />
        <Route path="my-students" element={<Guard ok={a.role === 'ADV'}><MyStudents /></Guard>} />
        <Route path="advisors" element={<Guard ok={a.can('advisors')}><Advisors /></Guard>} />
        <Route path="distribution" element={<Guard ok={a.can('distribution') && a.role !== 'ADV'}><Distribution /></Guard>} />
        <Route path="reports" element={<Guard ok={a.can('reports')}><Reports /></Guard>} />
        <Route path="messages" element={<Guard ok={a.can('messages')}><Messages /></Guard>} />
        <Route path="meetings" element={<Guard ok={a.can('meetings')}><Meetings /></Guard>} />
        <Route path="units" element={<Guard ok={a.can('units')}><Units /></Guard>} />
        <Route path="central" element={<Guard ok={a.can('central')}><Central /></Guard>} />
        <Route path="stats" element={<Guard ok={a.can('stats')}><Stats /></Guard>} />
        <Route path="users" element={<Guard ok={a.can('users', 2)}><Users /></Guard>} />
        <Route path="permissions" element={<Guard ok={a.can('permissions', 2)}><Permissions /></Guard>} />
        <Route path="structure" element={<Guard ok={a.can('structure')}><Structure /></Guard>} />
        <Route path="audit" element={<Guard ok={a.can('audit')}><Audit /></Guard>} />
        <Route path="notifications" element={<Notifications />} />
        <Route path="profile" element={<Profile />} />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Route>
    </Routes>
  </Suspense>;
}
