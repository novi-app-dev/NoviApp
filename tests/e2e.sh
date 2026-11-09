#!/usr/bin/env bash
# End-to-end test of the running API. Needs an EMPTY database (it creates the first admin).
#   docker compose down -v && docker compose up -d --build && bash tests/e2e.sh
# Usage: bash tests/e2e.sh [base-url]   (default http://localhost:8080)
set -u
BASE="${1:-http://localhost:8080}/api"
PASS=0; FAIL=0; BODY=""; CODE=""

call() { # method path [body] [userId]
  local args=(-s -o /tmp/e2e_body -w '%{http_code}' -X "$1" "$BASE$2" -H 'Content-Type: application/json')
  [ -n "${4:-}" ] && args+=(-H "X-User-Id: $4")
  [ -n "${3:-}" ] && args+=(-d "$3")
  CODE=$(curl "${args[@]}"); BODY=$(cat /tmp/e2e_body)
}

check() { # description expected-code [text that must be in the body]
  if [ "$CODE" = "$2" ] && { [ -z "${3:-}" ] || [[ "$BODY" == *"$3"* ]]; }; then
    PASS=$((PASS + 1)); echo "  ok   $1"
  else
    FAIL=$((FAIL + 1)); echo "  FAIL $1 - expected $2${3:+ with '$3'}, got $CODE: ${BODY:0:300}"
  fi
}

echo "Waiting for $BASE ..."
curl -s -o /dev/null --retry 60 --retry-connrefused --retry-delay 1 "$BASE/roles" || { echo "API not reachable"; exit 1; }

echo "Lookup data (seeded by the migration)"
call GET /roles;          check "3 roles seeded" 200 '"role":"Dispatcher"'
call GET /paymenttypes;   check "payment types seeded" 200 '"code":"CASH"'
call GET /categorytypes;  check "Driver/Vehicle types seeded" 200 '"type":"Vehicle"'

echo "Users"
call POST /users '{"username":"admin","fullName":"Admin","password":"e2e-test-pw","roleId":1}'
check "first admin without header" 201 '"createdById":null'
call POST /users '{"username":"x","fullName":"X","password":"e2e-test-pw","roleId":3}'
check "second user without header is rejected" 401
call POST /users '{"username":"maja","fullName":"Maja","password":"e2e-test-pw","roleId":3}' 1
check "dispatcher created by admin" 201 '"createdById":1'
call POST /users/verify-password '{"username":"maja","password":"e2e-test-pw"}'
check "correct password accepted" 200
call POST /users/verify-password '{"username":"maja","password":"wrong-password"}'
check "wrong password rejected" 401

echo "Tariffs"
call POST /tariffs '{"name":"City","startFee":2.5,"priceKm":1.2,"waitTimeHour":15,"isDefault":true}'
check "tariff City (default)" 201
call POST /tariffs '{"name":"Night","startFee":3,"priceKm":1.5,"waitTimeHour":18,"minDistance":2,"priceEstimationPercentageMargin":10,"isDefault":true}'
check "tariff Night (default)" 201
call GET /tariffs/default; check "only Night is default now" 200 '"name":"Night"'
call POST /tariffs '{"name":"Bad","startFee":1,"priceKm":1,"waitTimeHour":1,"priceEstimationPercentageMargin":150}'
check "margin 150 rejected" 400

echo "Companies and categories"
call POST /categories '{"typeId":1,"name":"Speaks German"}';  check "driver category" 201
call POST /categories '{"typeId":2,"name":"Station wagon"}';  check "vehicle category" 201
call POST /companies '{"name":"Bad d.o.o.","companyType":"External","taxableEntity":true}' 1
check "taxable company without tax rate rejected" 400
call POST /companies '{"name":"Hotel Union d.o.o.","shortName":"Union","category":"hotel","companyType":"External","phone":"01 308 1270","delayedPayment":true,"defaultPaymentTypeId":3,"defaultTariffId":1,"discountPercent":10,"signatureRequired":true,"taxableEntity":true,"defaultTaxRate":22}' 1
check "company created, phone normalized" 201 '"phone":"+38613081270"'
call PUT /companies/1/categories '[1,2]' 2;  check "assign 2 categories" 204
call GET /companies/1/categories;           check "company has Station wagon" 200 '"name":"Station wagon"'

echo "Call flow"
call POST /calls/incoming '{"phone":"041 123 456"}'
check "unknown number added on first call" 201 '"callCount":1'
call POST /calls/incoming '{"phone":"+386 41 123-456"}'
check "same number in other format, count 2" 201 '"callCount":2'
call POST /calls/2/answer '' 2;                  check "answer" 204
call POST /calls/2/end '{"isSuccessful":true}';  check "end successful" 204
call POST /calls/2/end '{"isSuccessful":true}';  check "end again (ignored)" 204
call PUT /phone-numbers/1 '{"phone":"041123456","companyId":1,"label":"Reception"}' 2
check "assign number to company" 204
call GET /phone-numbers/lookup/0038641123456
check "lookup: success counted once" 200 '"successCount":1'
check "lookup: company special requests" 200 '"name":"Speaks German"'
call GET /phone-numbers/1;  check "updated_by set, created_by NULL (auto)" 200 '"createdById":null'
call POST /calls/incoming '{"phone":""}';  check "hidden caller ID logged" 201 '"phone":"ANONYMOUS"'

echo "Rules"
call POST /phone-numbers '{"phone":"041 999 999","clientId":1,"companyId":1}' 1
check "client AND company rejected" 400
call POST /phone-numbers '{"phone":"+38641123456"}' 1
check "duplicate number -> 409" 409 'uq_phone'
call POST /clients '{"name":"Janez","companyId":1}' 1;  check "client of company" 201
call DELETE /companies/1 '' 1;                         check "company in use -> 409" 409
call POST /users/2/disable '' 1;                       check "disable maja" 204
call POST /clients '{"name":"Ana"}' 2;                 check "disabled user can't write" 401
call GET /users/2;                                     check "maja inactive" 200 '"isActive":false'

echo
echo "$PASS passed, $FAIL failed"
[ "$FAIL" -eq 0 ]
