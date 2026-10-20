#!/usr/bin/env bash
# تهيئة قاعدة البيانات على Linux/macOS (أو SQL Server في Docker)
# الاستخدام: ./scripts/setup-database.sh <server> <user> <password>
# مثال:      ./scripts/setup-database.sh localhost sa 'Aams#Dev2026!'
set -e
S=${1:-localhost}; U=${2:-sa}; P=${3:?اكتب كلمة مرور SQL Server}
DIR="$(cd "$(dirname "$0")/../database" && pwd)"
for f in 01_schema.sql 02_seed_reference.sql; do echo ">> $f"; sqlcmd -S "$S" -U "$U" -P "$P" -C -b -f 65001 -i "$DIR/$f"; done
read -p "تحميل البيانات التجريبية؟ (y/n): " d
[ "$d" = "y" ] && sqlcmd -S "$S" -U "$U" -P "$P" -C -b -f 65001 -i "$DIR/03_demo_data.sql"
echo "تمت التهيئة."
