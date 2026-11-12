#!/usr/bin/env bash
# End-to-end test of the running API. Needs an EMPTY database (it creates the first admin).
#   docker compose down -v && docker compose up -d --build && bash tests/e2e.sh
# Usage: bash tests/e2e.sh [base-url]   (default http://localhost:8080)
# PBX_API_KEY must match the API's Pbx:ApiKey (docker-compose default: dev-pbx-key).
set -u
BASE="${1:-http://localhost:8080}/api"
PBX="key:${PBX_API_KEY:-dev-pbx-key}"
PASS=0; FAIL=0; BODY=""; CODE=""

call() { # method path [body] [auth: JWT token, or "key:<pbx api key>"]
  local args=(-s -o /tmp/e2e_body -w '%{http_code}' -X "$1" "$BASE$2" -H 'Content-Type: application/json')
  case "${4:-}" in
    "")    ;;
    key:*) args+=(-H "X-Api-Key: ${4#key:}") ;;
    *)     args+=(-H "Authorization: Bearer $4") ;;
  esac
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

token() { sed -n 's/.*"token":"\([^"]*\)".*/\1/p' <<<"$BODY"; }

echo "Waiting for $BASE ..."
curl -s -o /dev/null --retry 60 --retry-all-errors --retry-delay 1 "$BASE/roles" || { echo "API not reachable"; exit 1; }

echo "Users and login"
call GET /roles;  check "not logged in -> 401" 401
call POST /users '{"username":"admin","fullName":"Admin","password":"e2e-test-pw","roleId":1}'
check "first admin without login" 201 '"createdById":null'
call POST /users '{"username":"x","fullName":"X","password":"e2e-test-pw","roleId":3}'
check "second user without login is rejected" 401
call POST /auth/login '{"username":"admin","password":"e2e-test-pw"}'
check "admin logs in" 200 '"role":"Administrator"'; ADMIN=$(token)
call POST /users '{"username":"maja","fullName":"Maja","password":"e2e-test-pw","roleId":3}' "$ADMIN"
check "dispatcher created by admin" 201 '"createdById":1'
call POST /auth/login '{"username":"maja","password":"wrong-password"}'
check "wrong password rejected" 401
call POST /auth/login '{"username":"maja","password":"e2e-test-pw"}'
check "dispatcher logs in" 200 '"token":'; MAJA=$(token)
call GET /auth/me '' "$MAJA";               check "auth/me" 200 '"username":"maja"'
call GET /roles '' "not-a-real-token";      check "invalid token -> 401" 401
call POST /users '{"username":"y","fullName":"Y","password":"e2e-test-pw","roleId":3}' "$MAJA"
check "dispatcher can't create users" 403
call GET /users '' "$MAJA";                 check "dispatcher can't list users" 403

echo "Lookup data (seeded by the migration)"
call GET /roles '' "$MAJA";          check "3 roles seeded" 200 '"role":"Dispatcher"'
call GET /paymenttypes '' "$MAJA";   check "payment types seeded" 200 '"code":"CASH"'
call GET /categorytypes '' "$MAJA";  check "Driver/Vehicle types seeded" 200 '"type":"Vehicle"'

echo "Tariffs"
call POST /tariffs '{"name":"X","startFee":1,"priceKm":1,"waitTimeHour":1}' "$MAJA"
check "dispatcher can't create tariffs" 403
call POST /tariffs '{"name":"City","startFee":2.5,"priceKm":1.2,"waitTimeHour":15,"isDefault":true}' "$ADMIN"
check "tariff City (default)" 201
call POST /tariffs '{"name":"Night","startFee":3,"priceKm":1.5,"waitTimeHour":18,"minDistance":2,"priceEstimationPercentageMargin":10,"isDefault":true}' "$ADMIN"
check "tariff Night (default)" 201
call GET /tariffs/default '' "$MAJA"; check "only Night is default now" 200 '"name":"Night"'
call POST /tariffs '{"name":"Bad","startFee":1,"priceKm":1,"waitTimeHour":1,"priceEstimationPercentageMargin":150}' "$ADMIN"
check "margin 150 rejected" 400

echo "Companies and categories"
call POST /categories '{"typeId":1,"name":"Speaks German"}' "$ADMIN";  check "driver category" 201
call POST /categories '{"typeId":2,"name":"Station wagon"}' "$ADMIN";  check "vehicle category" 201
call POST /companies '{"name":"Bad d.o.o.","companyType":"External","taxableEntity":true}' "$ADMIN"
check "taxable company without tax rate rejected" 400
call POST /companies '{"name":"Hotel Union d.o.o.","shortName":"Union","category":"hotel","companyType":"External","phone":"01 308 1270","delayedPayment":true,"defaultPaymentTypeId":3,"defaultTariffId":1,"discountPercent":10,"signatureRequired":true,"taxableEntity":true,"defaultTaxRate":22}' "$ADMIN"
check "company created, phone normalized" 201 '"phone":"+38613081270"'
call PUT /companies/1/categories '[1,2]' "$MAJA";   check "dispatcher can't change company categories" 403
call PUT /companies/1/categories '[1,2]' "$ADMIN";  check "assign 2 categories" 204
call GET /companies/1/categories '' "$MAJA";        check "company has Station wagon" 200 '"name":"Station wagon"'

echo "Call flow"
call POST /calls/incoming '{"phone":"041 123 456"}'
check "incoming without API key -> 401" 401
call POST /calls/incoming '{"phone":"041 123 456"}' "key:wrong-key"
check "incoming with wrong API key -> 401" 401
call POST /calls/incoming '{"phone":"041 123 456"}' "$PBX"
check "unknown number added on first call" 201 '"callCount":1'
call POST /calls/incoming '{"phone":"+386 41 123-456"}' "$PBX"
check "same number in other format, count 2" 201 '"callCount":2'
call POST /calls/2/answer '' "$PBX";                    check "phone system can't answer" 401
call POST /calls/2/answer '' "$MAJA";                   check "answer" 204
call GET /calls/2 '' "$MAJA";                           check "answered by maja" 200 '"answeredById":2'
call POST /calls/2/end '{"isSuccessful":true}' "$PBX";  check "end successful" 204
call POST /calls/2/end '{"isSuccessful":true}' "$PBX";  check "end again (ignored)" 204
call PUT /phone-numbers/1 '{"phone":"041123456","companyId":1,"label":"Reception"}' "$MAJA"
check "assign number to company" 204
call GET /phone-numbers/lookup/0038641123456 '' "$MAJA"
check "lookup: success counted once" 200 '"successCount":1'
check "lookup: company special requests" 200 '"name":"Speaks German"'
call GET /phone-numbers/1 '' "$MAJA";  check "updated_by set, created_by NULL (auto)" 200 '"createdById":null'
call POST /calls/incoming '{"phone":""}' "$PBX";  check "hidden caller ID logged" 201 '"phone":"ANONYMOUS"'
call DELETE /calls/1 '' "$MAJA";  check "dispatcher can't delete calls" 403

echo "Rules"
call POST /phone-numbers '{"phone":"041 999 999","clientId":1,"companyId":1}' "$MAJA"
check "client AND company rejected" 400
call POST /phone-numbers '{"phone":"+38641123456"}' "$MAJA"
check "duplicate number -> 409" 409 'uq_phone'
call POST /clients '{"name":"Janez","companyId":1}' "$MAJA";  check "client of company" 201
call DELETE /companies/1 '' "$MAJA";                         check "dispatcher can't delete companies" 403
call DELETE /companies/1 '' "$ADMIN";                        check "company in use -> 409" 409

echo "Drivers"
DRIVER='{"name":"Janez","surname":"Novak","driverNumber":"42","phone":"040 555 666","email":"janez@example.com","password":"driver-pw-1","companyId":1,"address":"Ljubljana","birthdate":"1985-04-12"}'
call POST /drivers "$DRIVER" "$MAJA";   check "dispatcher can't create drivers" 403
call POST /drivers "$DRIVER" "$ADMIN";  check "driver created, phone normalized" 201 '"phone":"+38640555666"'
check "password stored (not returned)" 201 '"hasPassword":true'
call POST /drivers "$DRIVER" "$ADMIN";  check "duplicate driver phone -> 409" 409
call POST /drivers '{"name":"Ana","surname":"Kos","driverNumber":"42","phone":"040 777 888"}' "$ADMIN"
check "duplicate driver number -> 409" 409 'ix_drivers_driver_number'
call POST /drivers '{"name":"X","surname":"Y","phone":"abc"}' "$ADMIN";  check "invalid phone -> 400" 400
call GET '/drivers?search=42' '' "$MAJA";  check "find driver by number" 200 '"driverNumber":"42"'
call GET /drivers '' "$MAJA";           check "dispatcher lists drivers" 200 '"surname":"Novak"'
call PUT /drivers/1/categories '[2]' "$ADMIN";  check "vehicle category on driver rejected" 400
call PUT /drivers/1/categories '[1]' "$ADMIN";  check "driver category assigned" 204
call GET '/drivers?categoryId=1' '' "$MAJA";    check "filter drivers by category" 200 '"total":1'
call GET /drivers/1/payment-info '' "$MAJA";    check "dispatcher can't see payment info" 403
call PUT /drivers/1/payment-info '{"accountHolder":"Janez Novak","iban":"si56 1910 0000 0123 438","bankName":"Test bank","taxNumber":"12345678","vatPayer":false}' "$ADMIN"
check "payment info saved" 204
call GET /drivers/1/payment-info '' "$ADMIN";   check "IBAN normalized" 200 '"iban":"SI56191000000123438"'
call PUT /drivers/1/payment-info '{"accountHolder":"X","iban":"not-an-iban"}' "$ADMIN";  check "invalid IBAN -> 400" 400
call POST /drivers/1/documents '{"documentType":"DrivingLicence","documentNumber":"E2E-L-1","licenceCategories":"B","issuedOn":"2020-01-10","validUntil":"2035-01-10"}' "$ADMIN"
check "driving licence added" 201 '"documentType":"DrivingLicence"'
call POST /drivers/1/documents '{"documentType":"TaxiPermit","documentNumber":"E2E-P-1","issuedOn":"2015-01-01","validUntil":"2020-01-01"}' "$ADMIN"
check "expired taxi permit added" 201
call POST /drivers/1/documents '{"documentType":"TaxiPermit","documentNumber":"E2E-P-2","issuedOn":"2030-01-01","validUntil":"2020-01-01"}' "$ADMIN"
check "issued after valid-until -> 400" 400
call GET '/drivers/1/documents?type=TaxiPermit&validOnly=true' '' "$MAJA";  check "no valid taxi permit" 200 '[]'
call GET '/drivers/1/documents?validOnly=true' '' "$MAJA";  check "valid licence listed" 200 '"documentNumber":"E2E-L-1"'
call POST /drivers/1/deactivate '' "$ADMIN";  check "deactivate driver" 204
call GET /drivers '' "$MAJA";                 check "inactive driver hidden from list" 200 '"total":0'
call GET /drivers/1 '' "$MAJA";               check "driver inactive, who and when set" 200 '"deactivatedById":1'
call POST /drivers/1/activate '' "$ADMIN";    check "activate driver" 204

echo "Vehicles"
VEHICLE='{"registration":"LJ AB-123","vehicleNumber":"7","make":"Skoda","model":"Octavia Combi","color":"Black","year":2022,"seats":4,"vin":"TMBJJ7NE0L0123456","companyId":1}'
call POST /vehicles "$VEHICLE" "$MAJA";   check "dispatcher can't create vehicles" 403
call POST /vehicles "$VEHICLE" "$ADMIN";  check "vehicle created, registration normalized" 201 '"registration":"LJAB123"'
call POST /vehicles '{"registration":"lj-ab 123","make":"VW","model":"Passat","seats":4}' "$ADMIN"
check "duplicate registration -> 409" 409 'ix_vehicles_registration'
call POST /vehicles '{"registration":"LJ XY-999","make":"VW","model":"Passat","seats":0}' "$ADMIN";  check "0 seats -> 400" 400
call PUT /vehicles/1/categories '[1]' "$ADMIN";  check "driver category on vehicle rejected" 400
call PUT /vehicles/1/categories '[2]' "$ADMIN";  check "vehicle category assigned" 204
call GET '/vehicles?categoryId=2' '' "$MAJA";    check "filter vehicles by category" 200 '"total":1'
call GET '/vehicles?search=ab-123' '' "$MAJA";   check "search by registration in any format" 200 '"vehicleNumber":"7"'
call GET '/vehicles?minSeats=5' '' "$MAJA";      check "no vehicle with 5+ seats" 200 '"total":0'
call POST /vehicles/1/documents '{"documentType":"Insurance","documentNumber":"E2E-INS-1","issuedBy":"Test insurer","issuedOn":"2026-01-01","validUntil":"2099-01-01"}' "$ADMIN"
check "insurance added" 201 '"documentType":"Insurance"'
call POST /vehicles/1/documents '{"documentType":"TechnicalInspection","documentNumber":"E2E-TP-1","issuedOn":"2019-01-01","validUntil":"2020-01-01"}' "$ADMIN"
check "expired technical inspection added" 201
call GET '/vehicles/1/documents?type=TechnicalInspection&validOnly=true' '' "$MAJA";  check "no valid technical inspection" 200 '[]'
call PUT /drivers/1 "${DRIVER%\}},\"defaultVehicleId\":1}" "$ADMIN";  check "driver gets default vehicle" 204
call GET /drivers/1 '' "$MAJA";  check "driver shows default vehicle" 200 '"defaultVehicle":"LJAB123"'
call POST /drivers '{"name":"Ana","surname":"Kos","phone":"040 777 888","defaultVehicleId":1}' "$ADMIN"
check "second driver shares the vehicle" 201 '"defaultVehicleId":1'
call POST /drivers '{"name":"Bor","surname":"Zupan","phone":"040 999 000","defaultVehicleId":999}' "$ADMIN"
check "unknown default vehicle -> 400" 400
call POST /vehicles/1/deactivate '' "$ADMIN";  check "deactivate vehicle" 204
call GET /drivers/1 '' "$MAJA";                check "default vehicle cleared on driver" 200 '"defaultVehicleId":null'
call POST /drivers '{"name":"Bor","surname":"Zupan","phone":"040 999 000","defaultVehicleId":1}' "$ADMIN"
check "inactive default vehicle -> 400" 400
call POST /vehicles/1/activate '' "$ADMIN";    check "activate vehicle" 204

echo "Passwords and disabling"
call POST /auth/change-password '{"currentPassword":"wrong-password","newPassword":"new-e2e-pw"}' "$MAJA"
check "change password with wrong current password" 400
call POST /auth/change-password '{"currentPassword":"e2e-test-pw","newPassword":"new-e2e-pw"}' "$MAJA"
check "change own password" 204
call POST /auth/login '{"username":"maja","password":"new-e2e-pw"}';  check "login with new password" 200
call POST /users/2/disable '' "$ADMIN";                   check "disable maja" 204
call POST /clients '{"name":"Ana"}' "$MAJA";              check "disabled user's token rejected" 401
call POST /auth/login '{"username":"maja","password":"new-e2e-pw"}';  check "disabled user can't log in" 401
call GET /users/2 '' "$ADMIN";                            check "maja inactive" 200 '"isActive":false'

echo
echo "$PASS passed, $FAIL failed"
[ "$FAIL" -eq 0 ]
