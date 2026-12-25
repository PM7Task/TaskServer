#!/usr/bin/env bash
set -euo pipefail

if [[ "${GITHUB_ACTIONS:-}" != "true" ]]; then
  echo "This smoke check uses an isolated GitHub Actions Docker runner."
  exit 1
fi

export COMPOSE_PROJECT_NAME="smarthire-smoke-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT}"
export SMARTHIRE_HTTP_PORT=15080
export SMARTHIRE_APPLICATION_EMAIL_MODE=local
export SMARTHIRE_POSTGRES_PORT=15432
export POSTGRES_PASSWORD="$(openssl rand -hex 24)"
export SMARTHIRE_POSTGRES_CONNECTION="Host=postgres;Database=smarthire;Username=smarthire;Password=$POSTGRES_PASSWORD"
export STORAGE_ACCESS_KEY="$(openssl rand -hex 16)"
export STORAGE_SECRET_KEY="$(openssl rand -hex 24)"
export AUTH_SIGNING_KEY="$(openssl rand -base64 48)"
demo_password="Aa1!$(openssl rand -hex 24)"
base="http://127.0.0.1:$SMARTHIRE_HTTP_PORT"
resume_dir="$(mktemp -d)"

cleanup() {
  rm -f "$resume_dir/resume.pdf" "$resume_dir/download.pdf"
  rmdir "$resume_dir"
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
  session="$(jq -nc --arg email "$account@example.invalid" --arg password "$demo_password" \
    '{email:$email,password:$password}' |
    curl --fail --silent --show-error -H 'Content-Type: application/json' --data-binary @- "$base/api/v1/auth/login")"
  token="$(jq -er --arg role "$role" 'select(.context.role == $role) | .accessToken' <<<"$session")"
  curl --fail --silent --show-error -H "Authorization: Bearer $token" "$base/api/v1/me" |
    jq -e --arg role "$role" '.context.role == $role and (.allowedActions | length > 0)' >/dev/null
  curl --fail --silent --show-error -H "Authorization: Bearer $token" "$base/api/v1/me/tasks?pageSize=1" |
    jq -e --arg role "$role" '.pageSize == 1 and (.items | type == "array") and
      (if $role == "candidate" then .items[0].kind == "completeResume"
       elif $role == "admin" then .items[0].kind == "createDepartment"
       else .total == 0 end)' >/dev/null
  printf 'Verified real HTTP login and /me for %s\n' "$role"
  case "$role" in
    candidate)
      candidate_token="$token"
      candidate_user="$(jq -er '.user.id' <<<"$session")" ;;
    hr) hr_token="$token" ;;
    hiringManager)
      manager_token="$token"
      manager_membership="$(jq -er '.context.membershipId' <<<"$session")" ;;
    interviewer)
      interviewer_token="$token"
      interviewer_user="$(jq -er '.user.id' <<<"$session")"
      interviewer_membership="$(jq -er '.context.membershipId' <<<"$session")" ;;
    admin)
      admin_token="$token"
      organization="$(jq -er '.context.organizationId' <<<"$session")" ;;
  esac
done

storage_container="$(docker compose ps -q storage)"
storage_ip="$(docker inspect --format '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$storage_container")"
storage_bucket="http://$storage_ip:7070/smarthire-documents"
printf '%%PDF-1.7\n%%%%EOF\n' >"$resume_dir/resume.pdf"
document_id="$(curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" \
  -F "file=@$resume_dir/resume.pdf" -F purpose=resume -F "ownerId=$candidate_user" "$base/api/v1/documents" |
  jq -er 'select(.scanStatus == "pending" and .mediaType == "application/pdf" and .purpose == "resume") | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/documents" |
  jq -e --arg id "$document_id" '.items | any(.id == $id)' >/dev/null
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' \
  -H "Authorization: Bearer $hr_token" "$base/api/v1/documents/$document_id")"
test "$code" = 404
key="$(docker compose exec -T postgres psql -U smarthire -d smarthire -Atq \
  -c "SELECT replace(storage_key::text, '-', '') FROM documents WHERE id = '$document_id'::uuid")"
test -n "$key"
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' "$storage_bucket/quarantine/$key")"
test "$code" = 403
curl --fail --silent --show-error --aws-sigv4 'aws:amz:us-east-1:s3' --user "$STORAGE_ACCESS_KEY:$STORAGE_SECRET_KEY" \
  "$storage_bucket/quarantine/$key" | cmp "$resume_dir/resume.pdf" -
for _ in {1..90}; do
  code="$(curl --silent --show-error --output "$resume_dir/download.pdf" --write-out '%{http_code}' \
    -H "Authorization: Bearer $candidate_token" "$base/api/v1/documents/$document_id/download")"
  if [[ "$code" == "200" ]]; then
    break
  fi
  test "$code" = 409
  sleep 2
done
test "$code" = 200
cmp "$resume_dir/resume.pdf" "$resume_dir/download.pdf"
printf 'Verified real HTTP document quarantine, private S3 object and download after ClamAV scan\n'
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' -X DELETE \
  -H "Authorization: Bearer $hr_token" "$base/api/v1/documents/$document_id")"
test "$code" = 404
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' -X DELETE \
  -H "Authorization: Bearer $candidate_token" "$base/api/v1/documents/$document_id")"
test "$code" = 204
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' \
  -H "Authorization: Bearer $candidate_token" "$base/api/v1/documents/$document_id/download")"
test "$code" = 404
for _ in {1..20}; do
  code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' \
    --aws-sigv4 'aws:amz:us-east-1:s3' --user "$STORAGE_ACCESS_KEY:$STORAGE_SECRET_KEY" \
    "$storage_bucket/quarantine/$key")"
  if [[ "$code" == "404" ]]; then
    break
  fi
  test "$code" = 200
  sleep 1
done
test "$code" = 404
printf 'Verified document removal and background deletion from S3\n'

message_template_path="$base/api/v1/templates/message"
message_draft='{"name":"Initial contact","subject":"Hello {{candidateName}}","body":"We would like to discuss {{vacancyTitle}}."}'
message_template="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" \
  -H 'Content-Type: application/json' --data-binary "$message_draft" "$message_template_path")"
message_template_id="$(jq -er 'select(.version == 1) | .id' <<<"$message_template")"
curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" \
  "$message_template_path/$message_template_id?version=1" | jq -e '.draft.subject == "Hello {{candidateName}}"' >/dev/null
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' \
  -H "Authorization: Bearer $candidate_token" "$message_template_path/$message_template_id")"
test "$code" = 403
printf 'Verified real HTTP message template creation and role access\n'

vacancy_path="$base/api/v1/vacancies"
draft="$(jq -nc --arg manager "$manager_membership" '{title:"Smoke vacancy",location:"Almaty",employmentType:"fullTime",
  hiringManagerMembershipId:$manager,content:{description:"Synthetic listing",requirements:[],responsibilities:[],criteria:[]}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" -H 'Content-Type: application/json' \
    --data-binary @- "$vacancy_path")"
vacancy_id="$(jq -er 'select(.status == "draft" and .version == 1) | .id' <<<"$draft")"

change_vacancy() {
  local caller="$1" action="$2" version="$3" expected_status="$4"
  jq -nc --argjson version "$version" '{version:$version}' |
    curl --fail --silent --show-error -H "Authorization: Bearer $caller" -H 'Content-Type: application/json' \
      --data-binary @- "$vacancy_path/$vacancy_id/$action" |
    jq -e --arg status "$expected_status" --argjson version "$version" '.status == $status and .version == ($version + 1)' >/dev/null
}

change_vacancy "$hr_token" submit 1 pendingApproval
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$base/api/v1/me/tasks" |
  jq -e --arg id "$vacancy_id" 'any(.items[]; .kind == "approveVacancy" and .entityId == $id)' >/dev/null
change_vacancy "$manager_token" approve 2 approved
public_card="$base/api/v1/public/vacancies/$vacancy_id"
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' "$public_card")"
test "$code" = 404
change_vacancy "$hr_token" publish 3 published
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$base/api/v1/me/tasks" |
  jq -e --arg id "$vacancy_id" 'all(.items[]; .entityId != $id)' >/dev/null
curl --fail --silent --show-error "$public_card" | jq -e '.status == "published" and .title == "Smoke vacancy"' >/dev/null

channels="$vacancy_path/$vacancy_id/publications"
channel="$(jq -nc '{source:"job-board",url:"https://example.invalid/listing",cost:{amountMinor:2000,currency:"KZT"}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" -H 'Content-Type: application/json' \
    --data-binary @- "$channels")"
channel_id="$(jq -er 'select(.source == "job-board" and .version == 1) | .id' <<<"$channel")"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$channels?pageSize=1" |
  jq -e --arg id "$channel_id" '.total == 1 and .items[0].id == $id' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" -H 'Content-Type: application/json' \
  --request PATCH --data-binary '{"version":1,"end":true}' "$channels/$channel_id" |
  jq -e '.endedAt != null and .version == 2' >/dev/null
curl --fail --silent --show-error "$public_card" | jq -e '.status == "published" and (has("publications") | not)' >/dev/null

replacement="$(jq -nc --arg user "$interviewer_user" '{userId:$user,role:"hr"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/organizations/$organization/memberships" | jq -er '.id')"
staff_card="$vacancy_path/$vacancy_id"
code="$(jq -nc --arg id "$replacement" '{version:4,recruiterMembershipId:$id}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- --output /dev/null --write-out '%{http_code}' "$staff_card")"
test "$code" = 204
code="$(curl --silent --show-error -H "Authorization: Bearer $hr_token" --output /dev/null --write-out '%{http_code}' "$staff_card")"
test "$code" = 404
replacement_token="$(jq -nc --arg id "$replacement" --arg password "$demo_password" \
  '{email:"interviewer@example.invalid",password:$password,membershipId:$id}' |
  curl --fail --silent --show-error -H 'Content-Type: application/json' --data-binary @- "$base/api/v1/auth/login" |
  jq -er '.accessToken')"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$staff_card" |
  jq -e --arg id "$replacement" '.status == "published" and .version == 5 and (.ownerIds | index($id) != null)' >/dev/null

templates="$base/api/v1/templates/vacancy"
template_draft='{"name":"Smoke template","title":"Templated support role","location":"Almaty","employmentType":"fullTime","content":{"description":"Synthetic draft","requirements":[],"responsibilities":[],"criteria":[]}}'
template_id="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
  --data-binary "$template_draft" "$templates" | jq -er 'select(.version == 1) | .id')"
jq -nc --argjson draft "$template_draft" '{version:1,draft:($draft | .title = "Revised role")}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$templates/$template_id" | jq -e '.version == 2' >/dev/null
templated_vacancy="$(jq -nc --arg template "$template_id" --arg manager "$manager_membership" \
  '{template:{id:$template,version:1},hiringManagerMembershipId:$manager}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" -H 'Content-Type: application/json' \
    --data-binary @- "$vacancy_path" | jq -er 'select(.title == "Templated support role" and .template.version == 1 and .status == "draft") | .id')"
code="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" --request DELETE \
  --output /dev/null --write-out '%{http_code}' "$templates/$template_id?version=2")"
test "$code" = 204
curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" "$vacancy_path/$templated_vacancy" |
  jq -e --arg id "$template_id" '.template.id == $id and .template.version == 1' >/dev/null

assessment_templates="$base/api/v1/templates/assessment"
assessment_question="$(cat /proc/sys/kernel/random/uuid)"
assessment_criterion="$(cat /proc/sys/kernel/random/uuid)"
assessment_body="$(jq -nc --arg question "$assessment_question" --arg criterion "$assessment_criterion" \
  '{name:"Synthetic assessment",type:"practicalTask",content:{instructions:"Describe the result",
    questions:[{id:$question,prompt:"What did you build?",type:"freeText",required:true}],
    criteria:[{id:$criterion,name:"Result quality",maxScore:10}]}}')"
assessment_template="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
  --data-binary "$assessment_body" "$assessment_templates" | jq -er 'select(.version == 1 and .draft.type == "practicalTask") | .id')"
jq -nc --argjson draft "$assessment_body" '{version:1,draft:($draft | .content.criteria[0].maxScore = 20)}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$assessment_templates/$assessment_template" |
  jq -e '.version == 2 and .draft.content.criteria[0].maxScore == 20' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" "$assessment_templates/$assessment_template?version=1" |
  jq -e '.version == 1 and .draft.content.criteria[0].maxScore == 10' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null \
  --write-out '%{http_code}' "$assessment_templates/$assessment_template")"
test "$code" = 403

offer_templates="$base/api/v1/templates/offer"
offer_template_body='{"name":"Synthetic offer","compensationMinor":45000000,"currency":"KZT","conditions":"Base compensation and benefits"}'
offer_template_id="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
  --data-binary "$offer_template_body" "$offer_templates" | jq -er 'select(.version == 1 and .draft.currency == "KZT") | .id')"
jq -nc --argjson draft "$offer_template_body" '{version:1,draft:($draft | .compensationMinor = 46000000)}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$offer_templates/$offer_template_id" |
  jq -e '.version == 2 and .draft.compensationMinor == 46000000' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $hr_token" "$offer_templates/$offer_template_id?version=1" |
  jq -e '.version == 1 and .draft.compensationMinor == 45000000' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null \
  --write-out '%{http_code}' "$offer_templates/$offer_template_id")"
test "$code" = 403

apply_key="$(cat /proc/sys/kernel/random/uuid)"
application_payload="$(jq -nc --arg id "$vacancy_id" '{vacancyId:$id}')"
submit_application() {
  curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H "Idempotency-Key: $apply_key" \
    -H 'Content-Type: application/json' --data-binary "$application_payload" "$base/api/v1/applications"
}
application="$(submit_application)"
application_id="$(jq -er 'select(.canonicalStage == "new" and .version == 1) | .id' <<<"$application")"
submit_application | jq -e --arg id "$application_id" '.id == $id and .version == 1' >/dev/null
application_path="$base/api/v1/applications/$application_id"
message_id="$(jq -nc --arg id "$message_template_id" '{template:{id:$id,version:1},sendEmail:true}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$application_path/messages" |
  jq -er 'select(.direction == "toCandidate" and .body == "We would like to discuss Smoke vacancy.") | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/messages" |
  jq -e --arg id "$message_id" '.items | any(.id == $id)' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/messages/$message_id/delivery" |
  jq -e '.channel == "inApp" and .status == "delivered"' >/dev/null
email_status() {
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/messages/$message_id/delivery" |
    jq -e '.email.status == "sent" and .email.sentAt != null' >/dev/null
}
for _ in {1..20}; do
  if email_status; then break; fi
  sleep 1
done
email_status
email_file_id="$(tr -d '-' <<<"$message_id")"
docker compose exec -T api cat "/tmp/smarthire-application-email/$email_file_id.json" |
  jq -e '.recipient == "candidate@example.invalid" and .body == "We would like to discuss Smoke vacancy."' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/messages/$message_id/delivery" |
  jq -e 'has("email") | not' >/dev/null
printf 'Verified queued email, local file delivery and recipient status isolation\n'
code="$(curl --silent --show-error -H "Authorization: Bearer $hr_token" --output /dev/null \
  --write-out '%{http_code}' "$application_path/messages")"
test "$code" = 404
reply_id="$(curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H 'Content-Type: application/json' \
  --data-binary '{"body":"Thank you for reaching out."}' "$base/api/v1/messages/$message_id/reply" |
  jq -er --arg id "$message_id" 'select(.replyToId == $id and .direction == "toRecruiter") | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$application_path/messages" |
  jq -e --arg id "$reply_id" '.items | any(.id == $id and .body == "Thank you for reaching out.")' >/dev/null
printf 'Verified real HTTP delivery and candidate reply for the assigned recruiter\n'
comment_id="$(jq -nc --arg id "$manager_membership" '{body:"Internal review note.",mentionMembershipIds:[$id]}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$application_path/comments" | jq -er '.id')"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$application_path/comments" |
  jq -e --arg id "$comment_id" '.items | any(.id == $id and .body == "Internal review note.")' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$base/api/v1/notifications" |
  jq -e --arg id "$application_id" '.items | any(.type == "applicationCommentMentioned" and .entityId == $id)' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null \
  --write-out '%{http_code}' "$application_path/comments")"
test "$code" = 403
printf 'Verified internal comments, staff mention and candidate denial\n'
follow_up_path="$base/api/v1/messages/$reply_id/follow-up"
jq -nc --arg due "$(date -u -d '+2 hours' '+%Y-%m-%dT%H:%M:%SZ')" '{dueAt:$due}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$follow_up_path" | jq -e '.version == 1 and .completedAt == null' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/me/tasks" |
  jq -e --arg id "$reply_id" '.items | any(.kind == "followUpMessage" and .messageId == $id)' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":1,"complete":true}' "$follow_up_path" | jq -e '.version == 2 and .completedAt != null' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/me/tasks" |
  jq -e --arg id "$reply_id" '.items | all(.messageId != $id)' >/dev/null
printf 'Verified creation and completion of the recruiter follow-up task\n'
timeline_path="$application_path/communications/timeline"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$timeline_path?sort=occurredAt" |
  jq -e '.total == 5 and ([.items[].kind] | sort) == ["commentAdded","followUpCompleted","followUpScheduled","messageReplied","messageSent"]' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$timeline_path" |
  jq -e '.total == 2 and ([.items[].kind] | sort) == ["messageReplied","messageSent"]' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$timeline_path" |
  jq -e '.total == 1 and .items[0].kind == "commentAdded"' >/dev/null
printf 'Verified role-specific communication history through real HTTP\n'
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/applications" |
  jq -e --arg id "$application_id" '.total == 1 and .items[0].id == $id' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":1}' "$application_path/withdraw" | jq -e '.canonicalStage == "withdrawn" and .version == 2' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$application_path/timeline" |
  jq -e '(.items | map(.canonicalStage)) == ["new","withdrawn"]' >/dev/null

curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" \
  "$base/api/v1/applications?vacancyId=$vacancy_id&stage=withdrawn" |
  jq -e --arg id "$application_id" '.total == 1 and .items[0].id == $id and (.items[0].candidateId | type == "string")' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$application_path" |
  jq -e '.canonicalStage == "withdrawn" and (.candidateDisplayName | length > 0) and (has("email") | not)' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$application_path/timeline" |
  jq -e '.total == 2 and .items[1].canonicalStage == "withdrawn"' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $hr_token" --output /dev/null --write-out '%{http_code}' "$application_path")"
test "$code" = 404

manual_profile="$(jq -nc --arg vacancy "$vacancy_id" \
  '{vacancyId:$vacancy,displayName:"Manual smoke candidate",email:"manual-smoke@example.invalid"}')"
create_manual_candidate() {
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary "$manual_profile" "$base/api/v1/candidates"
}
manual_candidate="$(create_manual_candidate | jq -er '.id')"
create_manual_candidate | jq -e --arg id "$manual_candidate" '.id == $id' >/dev/null
manual_key="$(cat /proc/sys/kernel/random/uuid)"
manual_payload="$(jq -nc --arg vacancy "$vacancy_id" --arg id "$manual_candidate" '{vacancyId:$vacancy,candidateId:$id}')"
submit_manual_application() {
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H "Idempotency-Key: $manual_key" \
    -H 'Content-Type: application/json' --data-binary "$manual_payload" "$base/api/v1/applications"
}
manual_application="$(submit_manual_application)"
manual_id="$(jq -er --arg id "$manual_candidate" 'select(.candidateId == $id and .canonicalStage == "new") | .id' <<<"$manual_application")"
submit_manual_application | jq -e --arg id "$manual_id" '.id == $id and .version == 1' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$base/api/v1/applications/$manual_id" |
  jq -e '.candidateDisplayName == "Manual smoke candidate" and (has("email") | not)' >/dev/null

import_key="$(cat /proc/sys/kernel/random/uuid)"
import_payload="$(jq -nc --arg vacancy "$vacancy_id" --arg key "$import_key" '{vacancyId:$vacancy,rows:[
  {displayName:"Imported smoke candidate",email:"import-smoke@example.invalid",idempotencyKey:$key},
  {displayName:"Invalid row",email:"bad email",idempotencyKey:$key}]}')"
import_candidates() {
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary "$import_payload" "$base/api/v1/candidates/import"
}
import_result="$(import_candidates)"
imported_id="$(jq -er 'select(.succeeded == 1 and .failed == 1 and .rows[1].errorCode == "invalid_input") | .rows[0].applicationId' <<<"$import_result")"
import_candidates | jq -e --arg id "$imported_id" '.rows[0].applicationId == $id and .rows[0].row == 1' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$base/api/v1/applications/$imported_id" |
  jq -e '.candidateDisplayName == "Imported smoke candidate" and .canonicalStage == "new"' >/dev/null

directory="$base/api/v1/candidates"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" \
  "$directory?vacancyId=$vacancy_id&origin=staffIntake&stage=new&search=Manual" |
  jq -e --arg id "$manual_candidate" '.total == 1 and .items[0].id == $id and .items[0].applicationCount == 1' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$directory/$manual_candidate" |
  jq -e '.origin == "staffIntake" and (has("email") | not)' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$directory/$manual_candidate/timeline" |
  jq -e --arg id "$manual_id" '.total == 1 and .items[0].applicationId == $id' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $hr_token" --output /dev/null --write-out '%{http_code}' "$directory/$manual_candidate")"
test "$code" = 404

classification="$directory/$manual_candidate"
tag_id="$(curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"name":"Available"}' "$classification/tags" | jq -er '.id')"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -X POST "$classification/reserve" >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$directory?tag=available&inReserve=true" |
  jq -e --arg id "$manual_candidate" --arg tag "$tag_id" '.total == 1 and .items[0].id == $id and .items[0].tags[0].id == $tag' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -X DELETE "$classification/reserve" >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -X DELETE "$classification/tags/$tag_id" >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$classification" |
  jq -e '.inReserve == false and (.tags | length == 0)' >/dev/null

segments="$base/api/v1/candidate-segments"
segment_id="$(jq -nc --arg vacancy "$vacancy_id" '{name:"Smoke reserve",filters:{vacancyId:$vacancy,search:"Manual",inReserve:true}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$segments" | jq -er 'select(.version == 1) | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$segments/$segment_id/candidates" |
  jq -e '.total == 0' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -X POST "$classification/reserve" >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$segments/$segment_id/candidates" |
  jq -e --arg id "$manual_candidate" '.total == 1 and .items[0].id == $id' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $hr_token" --output /dev/null --write-out '%{http_code}' "$segments/$segment_id/candidates")"
test "$code" = 404
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -X DELETE "$segments/$segment_id?version=1" >/dev/null

duplicate_id="$(jq -nc --arg vacancy "$vacancy_id" \
  '{vacancyId:$vacancy,displayName:"manual smoke candidate",email:"manual-match@example.invalid"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$directory" | jq -er '.id')"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$directory/duplicates?candidateId=$manual_candidate" |
  jq -e --arg id "$duplicate_id" '.total == 1 and .items[0].candidateId == $id and .items[0].reasons == ["sameDisplayName"] and (.items[0] | has("email") | not)' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $hr_token" --output /dev/null --write-out '%{http_code}' \
  "$directory/duplicates?candidateId=$manual_candidate")"
test "$code" = 404

jq -nc --arg source "$manual_candidate" --arg target "$duplicate_id" \
  '{sourceId:$source,targetId:$target,sourceVersion:1,targetVersion:1,reason:"Reviewed synthetic profiles"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$directory/merge" | jq -e '.applicationsMoved == 1 and .targetVersion == 2' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/applications/$manual_id" |
  jq -e --arg id "$duplicate_id" '.candidateId == $id and .version == 2 and .canonicalStage == "new"' >/dev/null
submit_manual_application | jq -e --arg id "$manual_candidate" '.candidateId == $id and .version == 1' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$directory/$duplicate_id" |
  jq -e '.applicationCount == 1 and .inReserve == true' >/dev/null

transfer_vacancy="$(jq -nc --arg manager "$manager_membership" \
  '{title:"Transfer vacancy",location:"Almaty",employmentType:"fullTime",hiringManagerMembershipId:$manager,
    content:{description:"Synthetic transfer destination",requirements:[],responsibilities:[],criteria:[]}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$vacancy_path" | jq -er '.id')"
vacancy_id="$transfer_vacancy" change_vacancy "$replacement_token" submit 1 pendingApproval
vacancy_id="$transfer_vacancy" change_vacancy "$manager_token" approve 2 approved
vacancy_id="$transfer_vacancy" change_vacancy "$replacement_token" publish 3 published

transferred_id="$(jq -nc --arg target "$transfer_vacancy" '{targetVacancyId:$target,version:2,reason:"Synthetic transfer"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/applications/$manual_id/transfer" |
  jq -er --arg source "$manual_id" --arg vacancy "$transfer_vacancy" 'select(.sourceApplicationId == $source and
    .sourceVersion == 3 and .targetVacancyId == $vacancy and .targetVersion == 1) | .targetApplicationId')"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/applications/$manual_id/timeline" |
  jq -e '.total == 3 and .items[1].statusReason == "candidate_merged" and .items[2].statusReason == "application_transferred"' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/applications/$transferred_id" |
  jq -e --arg vacancy "$transfer_vacancy" --arg id "$duplicate_id" '.vacancyId == $vacancy and .candidateId == $id and .canonicalStage == "new"' >/dev/null

pipelines="$base/api/v1/templates/pipeline"
start_stage="$(cat /proc/sys/kernel/random/uuid)"
review_stage="$(cat /proc/sys/kernel/random/uuid)"
reject_stage="$(cat /proc/sys/kernel/random/uuid)"
pipeline_draft="$(jq -nc --arg start "$start_stage" --arg review "$review_stage" --arg reject "$reject_stage" '{name:"Smoke pipeline",stages:[
  {id:$start,name:"Received",canonicalStage:"new",slaHours:24,assigneeRole:"hr"},
  {id:$review,name:"Manager review",canonicalStage:"screening",slaHours:48,assigneeRole:"hiringManager"},
  {id:$reject,name:"Rejected",canonicalStage:"rejected"}],
  transitions:[{fromStageId:$start,toStageId:$review},{fromStageId:$review,toStageId:$reject}]}')"
pipeline_id="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
  --data-binary "$pipeline_draft" "$pipelines" | jq -er 'select(.version == 1) | .id')"
next_start_stage="$(cat /proc/sys/kernel/random/uuid)"
jq -nc --argjson draft "$pipeline_draft" --arg start "$next_start_stage" \
  '{version:1,draft:($draft | .stages[1].slaHours = 72 | .stages[0].id = $start | .transitions[0].fromStageId = $start)}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$pipelines/$pipeline_id" | jq -e '.version == 2 and .draft.stages[1].slaHours == 72' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$pipelines/$pipeline_id?version=1" |
  jq -e --arg start "$start_stage" --arg review "$review_stage" '.version == 1 and .draft.stages[1].slaHours == 48
    and any(.draft.transitions[]; .fromStageId == $start and .toStageId == $review)' >/dev/null

vacancy_pipeline="$vacancy_path/$transfer_vacancy/pipeline"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$vacancy_pipeline" |
  jq -e '.version == 0 and .template == null' >/dev/null
assign_pipeline() {
  jq -nc --arg id "$pipeline_id" --argjson version "$1" --argjson revision "$2" \
    '{version:$version,templateId:$id,templateVersion:$revision}' |
    curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
      --request PATCH --data-binary @- "$vacancy_pipeline"
}
assign_pipeline 0 1 | jq -e --arg start "$start_stage" '.version == 1 and .template.version == 1 and .template.draft.stages[0].id == $start' >/dev/null
pipeline_apply_key="$(cat /proc/sys/kernel/random/uuid)"
pipeline_application_payload="$(jq -nc --arg id "$transfer_vacancy" '{vacancyId:$id}')"
submit_pipeline_application() {
  curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H "Idempotency-Key: $pipeline_apply_key" \
    -H 'Content-Type: application/json' --data-binary "$pipeline_application_payload" "$base/api/v1/applications"
}
pipeline_application_id="$(submit_pipeline_application | jq -er --arg start "$start_stage" 'select(.stageId == $start and .version == 1) | .id')"
assign_pipeline 1 2 | jq -e --arg start "$next_start_stage" '.version == 2 and .template.version == 2 and .template.draft.stages[0].id == $start' >/dev/null
submit_pipeline_application | jq -e --arg id "$pipeline_application_id" --arg start "$start_stage" '.id == $id and .stageId == $start' >/dev/null

code="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" --request DELETE \
  --output /dev/null --write-out '%{http_code}' "$pipelines/$pipeline_id?version=2")"
test "$code" = 204
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$vacancy_pipeline" |
  jq -e --arg start "$next_start_stage" '.template.version == 2 and .template.draft.stages[0].id == $start' >/dev/null

pipeline_application_path="$base/api/v1/applications/$pipeline_application_id"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$pipeline_application_path" |
  jq -e --arg review "$review_stage" '.allowedActions == ["transition","assignStage"] and .transitionTargets[0].id == $review and .stageDueAt != null' >/dev/null
jq -nc --arg stage "$review_stage" '{stageId:$stage,version:1}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$pipeline_application_path/transition" |
  jq -e --arg review "$review_stage" '.stageId == $review and .canonicalStage == "screening" and .version == 2
    and .stageDueAt != null and .stageAssigneeRole == "hiringManager"' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$pipeline_application_path/timeline" |
  jq -e '(.items | map(.canonicalStage)) == ["new","screening"]' >/dev/null

assignment_path="$pipeline_application_path/stage-assignee"
jq -nc --arg member "$manager_membership" '{version:2,membershipId:$member,reason:"Synthetic review assignment"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$assignment_path" |
  jq -e --arg member "$manager_membership" '.membershipId == $member and .version == 3 and .role == "hiringManager"' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$assignment_path" |
  jq -e --arg member "$manager_membership" '.total == 1 and .items[0].membershipId == $member' >/dev/null

decision_path="$pipeline_application_path/decision"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
  --data-binary '{"decision":"shortlist","version":3,"reason":"Synthetic shortlist review"}' "$decision_path" |
  jq -e '.decision == "shortlist" and .version == 4 and .canonicalStage == "screening"' >/dev/null
shortlist_url="$base/api/v1/applications?vacancyId=$transfer_vacancy&shortlisted=true"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$shortlist_url" |
  jq -e --arg id "$pipeline_application_id" '.total == 1 and .items[0].id == $id and .items[0].shortlisted' >/dev/null
jq -nc --arg stage "$reject_stage" '{decision:"reject",version:4,reason:"Synthetic rejection review",stageId:$stage}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
    --data-binary @- "$decision_path" | jq -e '.decision == "reject" and .canonicalStage == "rejected" and .version == 5' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$pipeline_application_path" |
  jq -e '.stageAssigneeMembershipId == null and .canonicalStage == "rejected"' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$pipeline_application_path" |
  jq -e '.statusReason == "application_rejected" and (has("rejectionReason") | not) and (has("shortlistReason") | not)' >/dev/null

bulk_path="$base/api/v1/applications/bulk-transition"
bulk_key="$(cat /proc/sys/kernel/random/uuid)"
default_interview="$(curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/applications/$transferred_id" |
  jq -er '.transitionTargets[] | select(.canonicalStage == "interview") | .id')"
bulk_payload="$(jq -nc --arg one "$transferred_id" --arg two "$pipeline_application_id" --arg stage "$default_interview" \
  '{items:[{applicationId:$one,stageId:$stage,version:1},{applicationId:$two,stageId:$stage,version:5}]}')"
submit_bulk() {
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H "Idempotency-Key: $bulk_key" \
    -H 'Content-Type: application/json' --data-binary "$bulk_payload" "$bulk_path"
}
bulk_result="$(submit_bulk)"
jq -e --arg one "$transferred_id" --arg two "$pipeline_application_id" '.items[0].applicationId == $one and
  .items[0].transition.canonicalStage == "interview" and .items[0].transition.version == 2 and
  .items[1].applicationId == $two and .items[1].code == "invalid_transition"' <<<"$bulk_result" >/dev/null
test "$(submit_bulk)" = "$bulk_result"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/applications/$transferred_id/timeline" |
  jq -e '.total == 2 and .items[1].version == 2' >/dev/null

outbox_ready=false
for ((attempt=0; attempt<30; attempt++)); do
  outbox_ready="$(docker compose exec -T postgres psql -U smarthire -d smarthire -Atq <<'SQL'
SELECT CASE WHEN
    (SELECT count(DISTINCT type) FROM notifications WHERE type IN ('NewApplication', 'ApplicationStatusChanged')) = 2
    AND NOT EXISTS (SELECT 1 FROM outbox_messages WHERE processed_at IS NULL OR dead_lettered_at IS NOT NULL)
  THEN 'true' ELSE 'false' END;
SQL
)"
  if [[ "$outbox_ready" == true ]]; then
    break
  fi
  sleep 1
done
test "$outbox_ready" = true

hire_publication="$(curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"source":"job-board","url":"https://example.invalid/hiring","cost":{"amountMinor":5000,"currency":"KZT"}}' \
  "$base/api/v1/vacancies/$vacancy_id/publications" | jq -er '.id')"
interview_application="$(jq -nc --arg vacancy "$vacancy_id" --arg publication "$hire_publication" '{vacancyId:$vacancy,publicationId:$publication}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" \
    -H "Idempotency-Key: $(cat /proc/sys/kernel/random/uuid)" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/applications" | jq -er '.id')"
jq -nc --arg stage "$default_interview" '{stageId:$stage,version:1}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/applications/$interview_application/transition" |
  jq -e '.canonicalStage == "interview"' >/dev/null
offer_start_date="$(date -u -d '+14 days' +%F)"
offer_key="$(cat /proc/sys/kernel/random/uuid)"
offer_draft_id="$(jq -nc --arg app "$interview_application" --arg template "$offer_template_id" --arg start "$offer_start_date" \
  '{applicationId:$app,startDate:$start,template:{id:$template,version:1}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    -H "Idempotency-Key: $offer_key" --data-binary @- "$base/api/v1/offers" |
  jq -er 'select(.status == "draft" and .revision == 1 and .compensationMinor == 45000000) | .id')"
offer_path="$base/api/v1/offers/$offer_draft_id"
jq -nc --arg start "$offer_start_date" \
  '{version:1,startDate:$start,terms:{compensationMinor:47000000,currency:"KZT",conditions:"Synthetic revised conditions"}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$offer_path" | jq -e '.version == 2 and .revision == 2' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$offer_path/versions" |
  jq -e '[.items[].compensationMinor] == [47000000,45000000]' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":2}' "$offer_path/submit" |
  jq -e '.status == "pendingApproval" and .version == 3 and .lastApproval.action == "submitted"' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":3,"reason":"Synthetic missing condition"}' "$offer_path/reject-approval" |
  jq -e '.status == "draft" and .version == 4 and .lastApproval.reason == "Synthetic missing condition"' >/dev/null
jq -nc --arg start "$offer_start_date" \
  '{version:4,startDate:$start,terms:{compensationMinor:47000000,currency:"KZT",conditions:"Synthetic corrected conditions"}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$offer_path" | jq -e '.version == 5 and .revision == 3' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":5}' "$offer_path/submit" | jq -e '.status == "pendingApproval" and .version == 6' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":6}' "$offer_path/approve" |
  jq -e '.status == "approved" and .version == 7 and .revision == 3 and .lastApproval.action == "approved"' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null --write-out '%{http_code}' "$offer_path")"
test "$code" = 404
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":7}' "$offer_path/send" |
  jq -e '.status == "sent" and .version == 8 and .revision == 3 and .sentAt != null' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/offers?status=sent" |
  jq -e --arg id "$offer_draft_id" 'any(.items[]; .id == $id and .status == "sent")' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$offer_path" |
  jq -e '.compensationMinor == 47000000 and .conditions == "Synthetic corrected conditions" and (has("lastApproval") | not)' >/dev/null
jq -nc --arg start "$offer_start_date" \
  '{version:8,startDate:$start,terms:{compensationMinor:48000000,currency:"KZT",conditions:"Synthetic revised sent offer"}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$offer_path/revise" |
  jq -e '.status == "draft" and .version == 9 and .revision == 4' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$offer_path" |
  jq -e '.status == "withdrawn" and .revision == 3 and .compensationMinor == 47000000 and .allowedActions == []' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":9}' "$offer_path/submit" | jq -e '.version == 10' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":10}' "$offer_path/approve" | jq -e '.version == 11' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":11}' "$offer_path/send" | jq -e '.version == 12 and .revision == 4' >/dev/null
response_key="$(cat /proc/sys/kernel/random/uuid)"
accept_offer() {
  curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H 'Content-Type: application/json' \
    -H "Idempotency-Key: $response_key" --data-binary '{"version":12,"decision":"accept"}' "$offer_path/respond"
}
offer_receipt="$(accept_offer)"
jq -e '.status == "accepted" and .version == 13 and .revision == 4 and .onboardingId != null' <<<"$offer_receipt" >/dev/null
accepted_onboarding="$(jq -er '.onboardingId' <<<"$offer_receipt")"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/onboarding?status=planned" |
  jq -e --arg id "$accepted_onboarding" '.items | any(.id == $id and .status == "planned" and (has("offerId") | not))' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/onboardings/$accepted_onboarding" |
  jq -e --arg id "$accepted_onboarding" '.id == $id and .status == "planned" and .version == 1' >/dev/null
printf 'Verified accepted-offer onboarding in candidate and recruiter views\n'
onboarding_document="$(curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" \
  -F "file=@$resume_dir/resume.pdf" -F "purpose=onboarding" -F "ownerId=$candidate_user" \
  -F "onboardingId=$accepted_onboarding" "$base/api/v1/documents" |
  jq -er --arg id "$accepted_onboarding" 'select(.purpose == "onboarding" and .onboardingId == $id and .scanStatus == "pending") | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" \
  "$base/api/v1/onboardings/$accepted_onboarding/documents" |
  jq -e --arg id "$onboarding_document" '.items | any(.id == $id)' >/dev/null
code="$(curl --silent --show-error --output /dev/null --write-out '%{http_code}' \
  -H "Authorization: Bearer $manager_token" "$base/api/v1/documents/$onboarding_document")"
test "$code" = 404
checklist="$base/api/v1/onboardings/$accepted_onboarding/tasks"
checklist_task="$(jq -nc --arg manager "$manager_membership" \
  '{title:"Check first-day access",assigneeMembershipId:$manager,required:true}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$checklist" | jq -er 'select(.version == 1 and .required) | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
  --request PATCH --data-binary '{"version":1,"completed":true}' "$checklist/$checklist_task" |
  jq -e '.version == 2 and .completedAt != null' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/onboarding?status=ready" |
  jq -e --arg id "$accepted_onboarding" '.items | any(.id == $id and .status == "ready")' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null \
  --write-out '%{http_code}' "$checklist")"
test "$code" = 403
printf 'Verified checklist assignment, completion and candidate readiness\n'
onboarding_template="$(curl --fail --silent --show-error -H "Authorization: Bearer $admin_token" -H 'Content-Type: application/json' \
  --data-binary '{"name":"First day","tasks":[{"title":"Meet the team","owner":"hiringManager","required":false,"dueDaysFromStart":0}]}' \
  "$base/api/v1/templates/onboarding" | jq -er 'select(.version == 1) | .id')"
onboarding_version="$(curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" \
  "$base/api/v1/onboardings/$accepted_onboarding" | jq -er '.version')"
jq -nc --arg template "$onboarding_template" --argjson version "$onboarding_version" \
  '{templateId:$template,templateVersion:1,onboardingVersion:$version}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$checklist/apply-template" |
  jq -e --arg manager "$manager_membership" --argjson version "$onboarding_version" \
    '.templateVersion == 1 and .onboardingVersion == ($version + 1) and (.tasks | length == 1) and .tasks[0].assigneeMembershipId == $manager' >/dev/null
printf 'Verified onboarding template application and task ownership\n'
new_start="$(date -u -d "$offer_start_date + 2 days" +%F)"
jq -nc --arg start "$new_start" --argjson version "$onboarding_version" \
  '{version:($version + 1),startDate:$start,contacts:[{name:"Welcome Team",email:"welcome@example.invalid"}]}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$base/api/v1/onboardings/$accepted_onboarding" |
  jq -e --arg start "$new_start" --argjson version "$onboarding_version" \
    '.startDate == $start and .version == ($version + 2) and .contacts[0].email == "welcome@example.invalid"' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/onboarding?status=ready" |
  jq -e --arg id "$accepted_onboarding" --arg start "$new_start" \
    '.items | any(.id == $id and .startDate == $start and .contacts[0].name == "Welcome Team")' >/dev/null
printf 'Verified updated onboarding start date and contacts in the candidate view\n'
onboarding_path="$base/api/v1/onboardings/$accepted_onboarding"
code="$(jq -nc --argjson version "$onboarding_version" '{version:($version + 2),reason:"Synthetic missed start"}' |
  curl --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- --output /dev/null --write-out '%{http_code}' "$onboarding_path/no-show")"
test "$code" = 409
test "$(accept_offer)" = "$offer_receipt"
code="$(curl --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":13,"reason":"Synthetic late withdrawal"}' --output /dev/null --write-out '%{http_code}' "$offer_path/withdraw")"
test "$code" = 409
verify_offer_notice() {
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" "$base/api/v1/notifications" |
    jq -e --arg id "$interview_application" '[.items[] | select(.entityId == $id and .type == "offerResponded")] | length == 1' >/dev/null
}
for attempt in {1..20}; do
  if verify_offer_notice; then
    break
  fi
  sleep 1
done
verify_offer_notice

assessment_due="$(date -u -d '+2 hours' +%FT%TZ)"
assessment_id="$(jq -nc --arg application "$interview_application" --arg template "$assessment_template" --arg due "$assessment_due" \
  '{applicationId:$application,templateId:$template,templateVersion:1,dueAt:$due}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/assessments" |
  jq -er 'select(.assessment.status == "assigned" and .templateVersion == 1 and .criteria[0].maxScore == 10) | .assessment.id')"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/assessments?status=assigned" |
  jq -e --arg id "$assessment_id" 'any(.items[]; .id == $id)' >/dev/null
assessment_path="$base/api/v1/assessments/$assessment_id"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$assessment_path" |
  jq -e '.instructions == "Describe the result" and (.questions | length) == 1 and (has("criteria") | not)' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":1,"reason":"Synthetic cancellation"}' "$assessment_path/cancel" |
  jq -e '.status == "cancelled" and .version == 2' >/dev/null
submitted_assessment="$(jq -nc --arg application "$interview_application" --arg template "$assessment_template" --arg due "$assessment_due" \
  '{applicationId:$application,templateId:$template,templateVersion:1,dueAt:$due}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/assessments" | jq -er '.assessment.id')"
submitted_assessment_path="$base/api/v1/assessments/$submitted_assessment"
jq -nc --arg question "$assessment_question" '{version:1,answers:[{questionId:$question,text:"Synthetic response"}]}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H 'Content-Type: application/json' \
    --data-binary @- "$submitted_assessment_path/submit" |
  jq -e '.status == "submitted" and .version == 2 and .submittedAt != null' >/dev/null
jq -nc --arg criterion "$assessment_criterion" '{version:2,scores:[{criterionId:$criterion,score:7}],comment:"Synthetic review"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
    --data-binary @- "$submitted_assessment_path/review" |
  jq -e '.assessment.status == "reviewed" and .review.scores[0].score == 7 and .review.scores[0].maxScore == 10' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$submitted_assessment_path" |
  jq -e '.assessment.status == "reviewed" and .answers[0].text == "Synthetic response" and (has("review") | not)' >/dev/null
compare_assessments="$base/api/v1/vacancies/$vacancy_id/candidate-comparison?templateId=$assessment_template&templateVersion=1"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$compare_assessments" |
  jq -e --arg application "$interview_application" 'any(.items[]; .applicationId == $application and
    .assessmentStatus == "reviewed" and .scores[0].score == 7)' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null --write-out '%{http_code}' "$compare_assessments")"
test "$code" = 403
interview_start="$(date -u -d '+23 hours' +%FT%TZ)"
interview_end="$(date -u -d '+24 hours' +%FT%TZ)"
schedule_payload="$(jq -nc --arg app "$interview_application" --arg start "$interview_start" --arg end "$interview_end" \
  --arg member "$interviewer_membership" '{applicationId:$app,startAt:$start,endAt:$end,mode:"online",
    locationOrJoinUrl:"https://meet.example.invalid/smoke",interviewerMembershipIds:[$member]}')"
scheduled_id="$(curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary "$schedule_payload" "$base/api/v1/interviews" | jq -er 'select(.status == "scheduled" and .version == 1) | .id')"
code="$(curl --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary "$schedule_payload" --output /dev/null --write-out '%{http_code}' "$base/api/v1/interviews")"
test "$code" = 409
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/interviews" |
  jq -e --arg id "$scheduled_id" 'any(.items[]; .id == $id and (has("interviewerMembershipIds") | not))' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $interviewer_token" "$base/api/v1/interviews/$scheduled_id" |
  jq -e --arg id "$scheduled_id" '.id == $id and .status == "scheduled"' >/dev/null
has_interview_reminder() {
  curl --fail --silent --show-error -H "Authorization: Bearer $1" "$base/api/v1/notifications" |
    jq -e --arg id "$scheduled_id" '[.items[] | select(.type == "interviewReminder" and .entityType == "interview" and .entityId == $id)] | length == 1' >/dev/null
}
for attempt in {1..20}; do
  if has_interview_reminder "$candidate_token" && has_interview_reminder "$interviewer_token"; then
    break
  fi
  sleep 1
done
has_interview_reminder "$candidate_token"
has_interview_reminder "$interviewer_token"
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$base/api/v1/notifications" |
  jq -e --arg id "$scheduled_id" 'all(.items[]; .entityId != $id)' >/dev/null

selectable_id="$(jq -c 'del(.startAt,.endAt)' <<<"$schedule_payload" |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/interviews" | jq -er 'select(.startAt == null and .endAt == null) | .id')"
slots_path="$base/api/v1/interviews/$selectable_id/slots"
slot_end="$(date -u -d '+1 day +2 hours' +%FT%TZ)"
slot_id="$(jq -nc --arg start "$interview_end" --arg end "$slot_end" '{startAt:$start,endAt:$end}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$slots_path" | jq -er 'select(.available) | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$slots_path" |
  jq -e --arg id "$slot_id" 'any(.items[]; .id == $id and .available)' >/dev/null
booking_key="$(cat /proc/sys/kernel/random/uuid)"
book_slot() {
  jq -nc --arg slot "$slot_id" '{slotId:$slot}' |
    curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H "Idempotency-Key: $booking_key" \
      -H 'Content-Type: application/json' --data-binary @- "$base/api/v1/interviews/$selectable_id/book"
}
booking="$(book_slot)"
jq -e --arg id "$selectable_id" --arg slot "$slot_id" '.interviewId == $id and .slotId == $slot and .version == 2' <<<"$booking" >/dev/null
test "$(book_slot)" = "$booking"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$slots_path" |
  jq -e --arg id "$slot_id" 'any(.items[]; .id == $id and (.available | not) and .version == 2)' >/dev/null

lifecycle="$base/api/v1/interviews/$selectable_id"
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":2}' "$lifecycle/confirm" | jq -e '.status == "confirmed" and .version == 3' >/dev/null
moved_end="$(date -u -d '+1 day +3 hours' +%FT%TZ)"
jq -nc --arg start "$slot_end" --arg end "$moved_end" \
  '{version:3,startAt:$start,endAt:$end,reason:"Synthetic schedule change"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$lifecycle/reschedule" | jq -e '.status == "scheduled" and .version == 4' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":4,"reason":"Synthetic cancellation"}' "$lifecycle/cancel" |
  jq -e '.status == "cancelled" and .version == 5' >/dev/null

elapse_interview() {
  docker compose exec -T postgres psql -U smarthire -d smarthire -v ON_ERROR_STOP=1 -v interview_id="$1" -q <<'SQL'
BEGIN;
UPDATE interviews
SET created_at = created_at - interval '2 days', start_at = start_at - interval '2 days', end_at = end_at - interval '2 days'
WHERE id = :'interview_id';
UPDATE interview_reservations
SET start_at = start_at - interval '2 days', end_at = end_at - interval '2 days'
WHERE interview_id = :'interview_id';
COMMIT;
SQL
}
plan_path="$base/api/v1/interviews/$scheduled_id"
criterion_id="$(cat /proc/sys/kernel/random/uuid)"
jq -nc --arg criterion "$criterion_id" --arg member "$interviewer_membership" \
  '{version:1,plan:{questions:["Describe a project"],criteria:[{id:$criterion,name:"Communication",interviewerMembershipIds:[$member]}]}}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$plan_path" | jq -e '.interviewVersion == 2 and .planVersion == 2' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $interviewer_token" "$plan_path/plan" |
  jq -e --arg id "$criterion_id" '.questions == ["Describe a project"] and .criteria == [{id:$id,name:"Communication"}]' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null --write-out '%{http_code}' "$plan_path/plan")"
test "$code" = 403
elapse_interview "$scheduled_id"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":2}' "$plan_path/complete" |
  jq -e '.status == "completed" and .version == 3' >/dev/null
evaluations_path="$plan_path/evaluations"
evaluation_id="$(jq -nc --arg criterion "$criterion_id" \
  '{criteriaScores:[{criterionId:$criterion,score:4}],comment:"Synthetic independent assessment"}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $interviewer_token" -H 'Content-Type: application/json' \
    --data-binary @- "$evaluations_path" | jq -er 'select(.status == "draft" and .version == 1) | .id')"
curl --fail --silent --show-error -H "Authorization: Bearer $interviewer_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":1}' "$evaluations_path/$evaluation_id/submit" |
  jq -e '.status == "submitted" and .version == 2' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" "$evaluations_path" |
  jq -e '.items == [] and .outcome == null and .version == 1' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $manager_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":1,"decision":"advance","reason":"Synthetic panel decision"}' "$plan_path/close-evaluation-round" |
  jq -e --arg id "$evaluation_id" '.version == 2 and .outcome.decision == "advance" and
    .outcome.missingEvaluatorMembershipIds == [] and .items[0].id == $id and .items[0].status == "locked"' >/dev/null
code="$(curl --silent --show-error -H "Authorization: Bearer $candidate_token" --output /dev/null --write-out '%{http_code}' "$evaluations_path")"
test "$code" = 403
absence_id="$(jq -c --arg start "$slot_end" --arg end "$moved_end" '.startAt = $start | .endAt = $end' <<<"$schedule_payload" |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$base/api/v1/interviews" | jq -er '.id')"
elapse_interview "$absence_id"
curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
  --data-binary '{"version":1,"reason":"Synthetic missed interview"}' "$base/api/v1/interviews/$absence_id/no-show" |
  jq -e '.status == "noShow" and .version == 2' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/interviews/$absence_id" |
  jq -e '.status == "noShow" and (has("noShowReason") | not)' >/dev/null

confirm_version="$(jq -nc --arg today "$(date -u +%F)" --argjson version "$onboarding_version" \
  '{version:($version + 2),startDate:$today}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --request PATCH --data-binary @- "$onboarding_path" | jq -er '.version')"
jq -nc --argjson version "$confirm_version" '{version:$version}' |
  curl --fail --silent --show-error -H "Authorization: Bearer $replacement_token" -H 'Content-Type: application/json' \
    --data-binary @- "$onboarding_path/start" |
  jq -e --argjson version "$confirm_version" '.status == "started" and .startedAt != null and .version == ($version + 1)' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/me/onboarding?status=started" |
  jq -e --arg id "$accepted_onboarding" '.items | any(.id == $id and .status == "started" and .startedAt != null)' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/applications/$interview_application" |
  jq -e '.canonicalStage == "hired"' >/dev/null
curl --fail --silent --show-error -H "Authorization: Bearer $candidate_token" "$base/api/v1/applications/$interview_application/timeline" |
  jq -e '[.items[] | select(.canonicalStage == "hired")] | length == 1' >/dev/null
printf 'Verified confirmed start and the hired application timeline\n'
for _ in {1..90}; do
  code="$(curl --silent --show-error --output "$resume_dir/download.pdf" --write-out '%{http_code}' \
    -H "Authorization: Bearer $replacement_token" "$base/api/v1/documents/$onboarding_document/download")"
  if [[ "$code" == "200" ]]; then
    break
  fi
  test "$code" = 409
  sleep 2
done
test "$code" = 200
cmp "$resume_dir/resume.pdf" "$resume_dir/download.pdf"
printf 'Verified protected download of a scanned onboarding document after start\n'
analytics_from="$(date -u -d '-1 day' +%FT%TZ)"
analytics_to="$(date -u -d '+1 day' +%FT%TZ)"
for report in overview funnel; do
  result="$(curl --fail --silent --show-error --get -H "Authorization: Bearer $replacement_token" \
    --data-urlencode "from=$analytics_from" --data-urlencode "to=$analytics_to" \
    --data-urlencode "vacancyId=$vacancy_id" "$base/api/v1/analytics/$report")"
  if [[ "$report" == overview ]]; then
    jq -e '.hired == 1 and .applications >= 1 and .hireRate > 0' <<<"$result" >/dev/null
  else
    jq -e '[.stages[] | select(.stage == "hired") | .reached] == [1]' <<<"$result" >/dev/null
  fi
done
printf 'Verified HTTP hiring overview and funnel against the confirmed hire\n'
curl --fail --silent --show-error --get -H "Authorization: Bearer $replacement_token" \
  --data-urlencode "from=$analytics_from" --data-urlencode "to=$analytics_to" \
  --data-urlencode "vacancyId=$vacancy_id" "$base/api/v1/analytics/sources" |
  jq -e '(.sources | any(.sourceCode == "job-board" and .hired == 1 and .costs[0].currency == "KZT"
    and .costs[0].costMinor == 5000 and .costs[0].costPerHireMinor == 5000)) and
    (.sources | any(.sourceId == null and .applicationsWithoutCost > 0 and .costs == null))' >/dev/null
printf 'Verified source attribution and cost per hire over HTTP\n'
