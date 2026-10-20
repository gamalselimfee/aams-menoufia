#!/usr/bin/env bash
# تشغيل المنظومة على Linux/macOS
# الاستخدام: ./scripts/run.sh <server> <user> <password>
S=${1:-localhost}; U=${2:-sa}; P=${3:?اكتب كلمة مرور SQL Server}
export ConnectionStrings__Default="Server=$S;Database=AAMS;User Id=$U;Password=$P;TrustServerCertificate=True"
export ASPNETCORE_ENVIRONMENT=Development
cd "$(dirname "$0")/../backend/AAMS.Api" && dotnet run --urls http://localhost:5080
