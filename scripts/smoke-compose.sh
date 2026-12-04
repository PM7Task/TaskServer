#!/usr/bin/env bash
set -euo pipefail

if [[ "${GITHUB_ACTIONS:-}" != "true" ]]; then
  echo "This smoke check uses an isolated GitHub Actions Docker runner."
  exit 1
fi

export COMPOSE_PROJECT_NAME="smarthire-smoke-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT}"
export SMARTHIRE_HTTP_PORT=15080
export SMARTHIRE_POSTGRES_PORT=15432
export POSTGRES_PASSWORD="$(openssl rand -hex 24)"
export SMARTHIRE_POSTGRES_CONNECTION="Host=postgres;Database=smarthire;Username=smarthire;Password=$POSTGRES_PASSWORD"
export STORAGE_ACCESS_KEY="$(openssl rand -hex 16)"
export STORAGE_SECRET_KEY="$(openssl rand -hex 24)"
export AUTH_SIGNING_KEY="$(openssl rand -base64 48)"
demo_password="Aa1!$(openssl rand -hex 24)"
base="http://127.0.0.1:$SMARTHIRE_HTTP_PORT"

cleanup() {
  docker compose down --volumes
}
trap cleanup EXIT

docker compose up --build --detach --wait --wait-timeout 210
for service in api postgres redis storage scanner; do
  docker compose ps --status running --services | grep -Fx "$service"
done

curl --fail --silent --show-error "$base/health/live"
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' "$base/health/ready")"
test "$code" = 503

export ConnectionStrings__Postgres="Host=127.0.0.1;Port=$SMARTHIRE_POSTGRES_PORT;Database=smarthire;Username=smarthire;Password=$POSTGRES_PASSWORD"
dotnet ef database update --configuration Release --no-build \
  --project src/SmartHire.Infrastructure --startup-project src/SmartHire.Api
docker compose exec -T -e "DemoSeed__Password=$demo_password" api dotnet SmartHire.Api.dll --seed-demo

curl --fail --silent --show-error "$base/health/ready"
curl --fail --silent --show-error "$base/openapi/v1.json" | jq -e '.paths["/api/v1/me"].get' >/dev/null
curl --fail --silent --show-error "$base/swagger/index.html" >/dev/null
curl --fail --silent --show-error "$base/api/v1/public/vacancies?pageSize=1" |
  jq -e '.page == 1 and .pageSize == 1 and (.items | type == "array")' >/dev/null

for pair in candidate:candidate hr:hr manager:hiringManager interviewer:interviewer admin:admin; do
  account="${pair%%:*}"
  role="${pair#*:}"
  token="$(jq -nc --arg email "$account@example.invalid" --arg password "$demo_password" \
    '{email:$email,password:$password}' |
    curl --fail --silent --show-error -H 'Content-Type: application/json' --data-binary @- "$base/api/v1/auth/login" |
    jq -er --arg role "$role" 'select(.context.role == $role) | .accessToken')"
  curl --fail --silent --show-error -H "Authorization: Bearer $token" "$base/api/v1/me" |
    jq -e --arg role "$role" '.context.role == $role and (.allowedActions | length > 0)' >/dev/null
  printf 'Verified real HTTP login and /me for %s\n' "$role"
done
