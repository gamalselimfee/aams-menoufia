# توثيق الواجهة البرمجية (REST API)

- جميع المسارات تبدأ بـ `/api` وتستقبل وترسل JSON.
- المصادقة: ترويسة `Authorization: Bearer <token>` من `POST /api/auth/login`.
- الأخطاء تعود بالشكل `{ "message": "..." }` برسالة عربية ورمز الحالة المناسب (400، 401، 403، 404، 409، 423، 429).
- القوائم تدعم `page` و `pageSize` وتعيد `{ items, total, page, pageSize }`.
- الإشعارات الفورية: SignalR على `/hubs/notifications` (الحدث `notify`)، والرمز في `access_token`.
- واجهة التكامل `/api/integration/*` تستخدم الترويسة `X-Api-Key` بدل JWT.

## المستخدمون

| الطريقة | المسار |
|---|---|
| GET | `/api/users` |
| GET | `/api/users/{id:int}` |
| POST | `/api/users` |
| PUT | `/api/users/{id:int}` |
| POST | `/api/users/{id:int}/toggle` |
| POST | `/api/users/{id:int}/reset-password` |

## الصلاحيات

| الطريقة | المسار |
|---|---|
| GET | `/api/permissions` |
| PUT | `/api/permissions` |
| POST | `/api/permissions/reset` |

## الهيكل الأكاديمي

| الطريقة | المسار |
|---|---|
| GET | `/api/structure` |
| GET | `/api/structure/departments/{id:int}/staff` |
| POST | `/api/structure/faculties` |
| PUT | `/api/structure/faculties/{id:int}` |
| POST | `/api/structure/departments` |
| PUT | `/api/structure/departments/{id:int}` |
| POST | `/api/structure/terms` |
| POST | `/api/structure/terms/{id:int}/current` |

## سجل التدقيق

| الطريقة | المسار |
|---|---|
| GET | `/api/audit` |
| GET | `/api/audit/actions` |

## المرشدون

| الطريقة | المسار |
|---|---|
| GET | `/api/advisors` |
| GET | `/api/advisors/{id:int}` |
| PUT | `/api/advisors/{id:int}` |
| POST | `/api/advisors/{id:int}/end` |
| POST | `/api/advisors/{id:int}/reactivate` |
| GET | `/api/advisors/candidates` |
| POST | `/api/advisors/assign` |

## الطلاب

| الطريقة | المسار |
|---|---|
| GET | `/api/students` |
| POST | `/api/students/import` |

## distribution

| الطريقة | المسار |
|---|---|
| GET | `/api/distribution` |
| GET | `/api/distribution/{id:int}` |
| POST | `/api/distribution` |
| PUT | `/api/distribution/{id:int}/items` |
| POST | `/api/distribution/{id:int}/auto` |
| POST | `/api/distribution/{id:int}/submit` |
| POST | `/api/distribution/{id:int}/approve` |
| POST | `/api/distribution/{id:int}/return` |
| DELETE | `/api/distribution/{id:int}` |
| POST | `/api/distribution/transfer` |

## الجلسات الإرشادية

| الطريقة | المسار |
|---|---|
| GET | `/api/sessions` |
| POST | `/api/sessions` |
| DELETE | `/api/sessions/{id:int}` |

## المصادقة والجلسة

| الطريقة | المسار |
|---|---|
| GET | `/api/auth/me` |
| POST | `/api/auth/switch-role` |
| POST | `/api/auth/logout` |
| POST | `/api/auth/change-password` |

## القوائم المرجعية

| الطريقة | المسار |
|---|---|
| GET | `/api/lookups` |

## فحص الحالة

| الطريقة | المسار |
|---|---|
| GET | `/api/health` |

## studentportal

| الطريقة | المسار |
|---|---|
| GET | `/api/studentportal/me` |

## المراسلات

| الطريقة | المسار |
|---|---|
| GET | `/api/messages` |
| GET | `/api/messages/{id:int}` |
| GET | `/api/messages/recipients` |
| POST | `/api/messages` |
| POST | `/api/messages/{id:int}/archive` |
| DELETE | `/api/messages/{id:int}` |

## الإشعارات

| الطريقة | المسار |
|---|---|
| GET | `/api/notifications` |
| GET | `/api/notifications/summary` |
| POST | `/api/notifications/{id:long}/read` |
| POST | `/api/notifications/read-all` |

## الاجتماعات

| الطريقة | المسار |
|---|---|
| GET | `/api/meetings` |
| GET | `/api/meetings/{id:int}` |
| POST | `/api/meetings` |
| PUT | `/api/meetings/{id:int}/minutes` |
| POST | `/api/meetings/{id:int}/held` |
| POST | `/api/meetings/{id:int}/cancel` |
| POST | `/api/meetings/{id:int}/recommendations` |
| POST | `/api/meetings/{id:int}/tasks` |
| POST | `/api/meetings/tasks/{taskId:int}/toggle` |

## التقارير

| الطريقة | المسار |
|---|---|
| GET | `/api/reports` |
| GET | `/api/reports/{id:int}` |
| POST | `/api/reports` |
| PUT | `/api/reports/{id:int}` |
| POST | `/api/reports/{id:int}/submit` |
| POST | `/api/reports/{id:int}/approve` |
| POST | `/api/reports/{id:int}/return` |
| POST | `/api/reports/{id:int}/reject` |
| DELETE | `/api/reports/{id:int}` |
| POST | `/api/reports/{id:int}/revise` |
| GET | `/api/reports/prefill` |
| GET | `/api/reports/late` |
| POST | `/api/reports/remind` |

## المرفقات

| الطريقة | المسار |
|---|---|
| POST | `/api/attachments` |
| GET | `/api/attachments/{id:int}` |

## وحدات الكليات

| الطريقة | المسار |
|---|---|
| GET | `/api/units/{facultyId:int}` |
| PUT | `/api/units/{facultyId:int}` |
| GET | `/api/units/{facultyId:int}/candidates` |
| POST | `/api/units/{facultyId:int}/members` |
| POST | `/api/units/{facultyId:int}/committees` |
| POST | `/api/units/{facultyId:int}/decisions` |

## الوحدة المركزية

| الطريقة | المسار |
|---|---|
| GET | `/api/central/compare` |
| GET | `/api/central/kpis` |
| GET | `/api/central/plans` |
| PUT | `/api/central/plans/{id:int}` |
| GET | `/api/central/upper-reports` |
| POST | `/api/central/upper-report` |

## لوحة المعلومات

| الطريقة | المسار |
|---|---|
| GET | `/api/dashboard` |

## التقارير الإحصائية

| الطريقة | المسار |
|---|---|
| GET | `/api/stats/{key}` |

## التكامل (ابن الهيثم)

| الطريقة | المسار |
|---|---|
| GET | `/api/integration/ping` |
| POST | `/api/integration/students` |
