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
  # body via stdin: on Windows, command-line arguments lose UTF-8 (š, č, ž) on the way to curl.exe
  [ -n "${3:-}" ] && args+=(--data-binary @-)
  CODE=$(printf '%s' "${3:-}" | curl "${args[@]}"); BODY=$(cat /tmp/e2e_body)
}

check() { # description expected-code [text that must be in the body]
  if [ "$CODE" = "$2" ] && { [ -z "${3:-}" ] || [[ "$BODY" == *"$3"* ]]; }; then
    PASS=$((PASS + 1)); echo "  ok   $1"
  else
    FAIL=$((FAIL + 1)); echo "  FAIL $1 - expected $2${3:+ with '$3'}, got $CODE: ${BODY:0:300}"
  fi
}

check_re() { # description expected-code regex the body must match
  if [ "$CODE" = "$2" ] && [[ "$BODY" =~ $3 ]]; then
    PASS=$((PASS + 1)); echo "  ok   $1"
  else
    FAIL=$((FAIL + 1)); echo "  FAIL $1 - expected $2 matching /$3/, got $CODE: ${BODY:0:300}"
  fi
}

check_absent() { # description text that must NOT be in the body (status already checked)
  if [[ "$BODY" != *"$2"* ]]; then PASS=$((PASS + 1)); echo "  ok   $1"
  else FAIL=$((FAIL + 1)); echo "  FAIL $1 - '$2' found in: ${BODY:0:300}"; fi
}

check_near() { # description actual expected (numbers, within 0.11)
  if awk -v a="$2" -v e="$3" 'BEGIN { d = a - e; exit !(a != "" && d < 0.11 && d > -0.11) }'; then
    PASS=$((PASS + 1)); echo "  ok   $1"
  else FAIL=$((FAIL + 1)); echo "  FAIL $1 - expected about $3, got '$2'"; fi
}

token() { sed -n 's/.*"token":"\([^"]*\)".*/\1/p' <<<"$BODY"; }
field() { grep -o "\"$1\":[^,}]*" <<<"$BODY" | head -1 | cut -d: -f2- | tr -d '"'; } # first value of a JSON field

echo "Waiting for $BASE ..."
# a loop rather than curl --retry: right after `docker compose up` curl sometimes gave up at once
for i in $(seq 1 120); do
  [ "$(curl -s -o /dev/null -w '%{http_code}' "$BASE/roles")" = 401 ] && break
  [ "$i" = 120 ] && { echo "API not reachable"; exit 1; }
  sleep 1
done
# map services (first import can take long; later starts are quick)
OSRM_URL="${OSRM_URL:-http://127.0.0.1:5000}"; NOMINATIM_URL="${NOMINATIM_URL:-http://127.0.0.1:8081}"
echo "Waiting for OSRM ($OSRM_URL) and Nominatim ($NOMINATIM_URL) ..."
for i in $(seq 1 360); do
  curl -sf -o /dev/null "$OSRM_URL/nearest/v1/driving/14.5060,46.0514" && [ "$(curl -s "$NOMINATIM_URL/status")" = "OK" ] && break
  [ "$i" = 360 ] && { echo "Map services not ready after 30 min"; exit 1; }
  sleep 5
done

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
call POST /categories '{"typeId":1,"name":"Speaks German"}' "$ADMIN";  check "driver category" 201; CAT_DRV=$(field id)
call POST /categories '{"typeId":2,"name":"Station wagon"}' "$ADMIN";  check "vehicle category" 201; CAT_VEH=$(field id)
call POST /companies '{"name":"Bad d.o.o.","companyType":"External","taxableEntity":true}' "$ADMIN"
check "taxable company without tax rate rejected" 400
call POST /companies '{"name":"Hotel Union d.o.o.","shortName":"Union","category":"hotel","companyType":"External","phone":"01 308 1270","delayedPayment":true,"defaultPaymentTypeId":3,"defaultTariffId":1,"discountPercent":10,"signatureRequired":true,"taxableEntity":true,"defaultTaxRate":22}' "$ADMIN"
check "company created, phone normalized" 201 '"phone":"+38613081270"'
call PUT /companies/1/categories "[$CAT_DRV,$CAT_VEH]" "$MAJA";   check "dispatcher can't change company categories" 403
call PUT /companies/1/categories "[$CAT_DRV,$CAT_VEH]" "$ADMIN";  check "assign 2 categories" 204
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


echo "Phone extensions (calls pop up on the dispatcher whose extension rings)"
call PUT /users/2 '{"username":"maja","fullName":"Maja","roleId":3,"extension":" 101 "}' "$ADMIN"
check "admin sets maja's extension" 204
call GET /users/2 '' "$ADMIN";  check "extension stored trimmed" 200 '"extension":"101"'
call PUT /users/2 '{"username":"maja","fullName":"Maja K","roleId":3}' "$ADMIN"
check "edit without the extension field" 204
call GET /users/2 '' "$ADMIN";  check "...keeps the extension" 200 '"extension":"101"'
call POST /users '{"username":"dup","fullName":"Dup","password":"e2e-test-pw","roleId":3,"extension":"101"}' "$ADMIN"
check "same extension twice -> 409" 409
call POST /calls/incoming '{"phone":"051 555 111","extensions":["101","102"]}' "$PBX"
check "incoming with ringing extensions" 201 '"callId":'; EXT_CALL=$(field callId)
call POST /calls/$EXT_CALL/ringing '{"extensions":["103"]}' "$PBX";  check "more extensions ringing" 204
call POST /calls/999999/ringing '{"extensions":["103"]}' "$PBX";     check "ringing for unknown call -> 404" 404
call POST /calls/$EXT_CALL/answered '{"extension":"999"}' "$PBX";    check "answered on an extension no user has" 204
call GET /calls/$EXT_CALL '' "$MAJA";  check "...is not stored as answered" 200 '"answeredAt":null'
call POST /calls/$EXT_CALL/answered '{"extension":"101"}' "$PBX";    check "answered on maja's extension" 204
call GET /calls/$EXT_CALL '' "$MAJA";  check "answered by maja (from the extension)" 200 '"answeredById":2'
call POST /calls/$EXT_CALL/answered '{"extension":"101"}' '';         check "answered without API key -> 401" 401
call POST /calls/$EXT_CALL/answered '{"extension":"101"}' "$MAJA";   check "dispatcher can't report answers (phone system only)" 401
call POST /calls/$EXT_CALL/end '{"isSuccessful":true}' "$PBX";       check "extension call ends" 204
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
call PUT /drivers/1/categories "[$CAT_VEH]" "$ADMIN";  check "vehicle category on driver rejected" 400
call PUT /drivers/1/categories "[$CAT_DRV]" "$ADMIN";  check "driver category assigned" 204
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
call PUT /vehicles/1/categories "[$CAT_DRV]" "$ADMIN";  check "driver category on vehicle rejected" 400
call PUT /vehicles/1/categories "[$CAT_VEH]" "$ADMIN";  check "vehicle category assigned" 204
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
ANA=$(field id)
call POST /drivers '{"name":"Bor","surname":"Zupan","phone":"040 999 000","defaultVehicleId":999}' "$ADMIN"
check "unknown default vehicle -> 400" 400
call POST /vehicles/1/deactivate '' "$ADMIN";  check "deactivate vehicle" 204
call GET /drivers/1 '' "$MAJA";                check "default vehicle cleared on driver" 200 '"defaultVehicleId":null'
call POST /drivers '{"name":"Bor","surname":"Zupan","phone":"040 999 000","defaultVehicleId":1}' "$ADMIN"
check "inactive default vehicle -> 400" 400
call POST /vehicles/1/activate '' "$ADMIN";    check "activate vehicle" 204


echo "Document warnings"
call GET /settings/documents '' "$MAJA";                  check "default warning 30 days (any staff reads it)" 200 '"warnDays":30'
call PUT /settings/documents '{"warnDays":45}' "$MAJA";   check "dispatcher can't change it" 403
call PUT /settings/documents '{"warnDays":400}' "$ADMIN"; check "over 365 days -> 400" 400
call PUT /settings/documents '{"warnDays":45}' "$ADMIN";  check "admin sets 45 days" 204
call GET /documents/expiring '' "$MAJA";  check "expired taxi permit listed" 200 '"documentNumber":"E2E-P-1"'
check "expired technical inspection listed" 200 '"documentNumber":"E2E-TP-1"'
check "uses the setting" 200 '"days":45'
check_absent "licence valid for years not listed" 'E2E-L-1'
call POST /drivers/1/documents '{"documentType":"TaxiPermit","documentNumber":"E2E-P-3","issuedOn":"2026-01-01","validUntil":"2099-01-01"}' "$ADMIN"
check "new taxi permit added" 201
call GET /documents/expiring '' "$MAJA";  check_absent "old permit replaced by the new one: no warning" 'E2E-P-1'
echo "Geo (Nominatim + OSRM)"
call GET '/geo/search?q=Pre%C5%A1ernov%20trg%2C%20Ljubljana' '' "$MAJA";  check "address search finds Ljubljana" 200 'Ljubljana'
call GET '/geo/route?fromLat=46.0514&fromLng=14.5060&toLat=46.2237&toLng=14.4576' '' "$MAJA"
check_re "route centre -> airport is 20-35 km" 200 '"distanceKm":(2[0-9]|3[0-5])(\.|,|})'
check "route without shape= has no line" 200 '"shape":null'
call GET '/geo/route?fromLat=46.0514&fromLng=14.5060&toLat=46.2237&toLng=14.4576&shape=true' '' "$MAJA"
check_re "route line as [lat,lng] points" 200 '"shape":\[\[46\.[0-9]+,14\.[0-9]+\],'

echo "Commission"
call GET /settings/commission '' "$ADMIN";   check "default commission 0 %" 200 '"percent":0'
call PUT /settings/commission '{"percent":20}' "$MAJA";   check "dispatcher can't change the commission" 403
call GET /settings/commission '' "$MAJA";                 check "dispatcher can't read the commission" 403
call PUT /settings/commission '{"percent":120}' "$ADMIN"; check "commission over 100 % -> 400" 400
call PUT /settings/commission '{"percent":20}' "$ADMIN";  check "admin sets 20 %" 204
call POST /drivers '{"name":"Provizija","surname":"Test","phone":"040 222 333","commissionPercent":30}' "$ADMIN"
check "driver with own commission %" 201 '"commissionPercent":30'
call POST /drivers '{"name":"Napaka","surname":"Test","phone":"040 222 334","commissionPercent":150}' "$ADMIN"
check "driver commission over 100 % -> 400" 400

echo "Rides"
AIRPORT='"destinationAddress":"Letališče Jožeta Pučnika Ljubljana","destinationLat":46.2237,"destinationLng":14.4576'
call POST /calls/incoming '{"phone":"041 123 456"}' "$PBX";  CALL=$(field callId)
call POST /rides "{\"callId\":$CALL,\"pickupAddress\":\"Prešernov trg, Ljubljana\",$AIRPORT,\"passengers\":2}" "$MAJA"
check "ride from hotel call: company copied" 201 '"company":"Hotel Union d.o.o."'
check "company payment type (invoice)" 201 '"paymentTypeId":3'
check "company discount and signature" 201 '"discountPercent":10'
check "company special requests" 201 '"name":"Speaks German"'
check_re "pickup geocoded" 201 '"pickupLat":46\.05'
check_re "route distance from OSRM" 201 '"routeDistanceKm":(2[0-9]|3[0-5])\.'
RIDE_A=$(field id); KM=$(field routeDistanceKm); COMPANY=$(field companyId); PRICE_A=$(field estimatedPriceMin)
call GET "/rides?phone=041%20123%20456" '' "$MAJA";  check "rides by caller phone (order form history)" 200 "\"id\":$RIDE_A,"
call GET "/rides?phone=031%20000%20000" '' "$MAJA";  check "no rides for another number" 200 '"total":0'
check_near "estimate = (2.5 + km * 1.2) - 10%" "$PRICE_A" "$(awk -v k="$KM" 'BEGIN { print (2.5 + k * 1.2) * 0.9 }')"
ESTIMATE='"pickupLat":46.0514,"pickupLng":14.5060,"destinationLat":46.2237,"destinationLng":14.4576'
call POST /rides/estimate "{$ESTIMATE,\"companyId\":$COMPANY}" "$MAJA"
check "order form estimate: company discount" 200 '"discountPercent":10'
check_re "order form estimate has the route line" 200 '"shape":\[\['
check_near "order form estimate = saved ride's estimate" "$(field priceMin)" "$PRICE_A"
call POST /rides/estimate "{$ESTIMATE,\"tariffId\":2}" "$MAJA";  check "estimate with Night tariff" 200 '"tariff":"Night"'
call POST /rides/estimate "{$ESTIMATE,\"companyId\":999}" "$MAJA";  check "estimate for unknown company -> 400" 400
call POST /rides/estimate '{"pickupLat":46.05,"pickupLng":14.5}' "$MAJA";  check "estimate without destination -> 400" 400
call GET /rides/999999/nearest-units '' "$MAJA";  check "nearest cars for unknown ride -> 404" 404
call POST /rides '{"pickupAddress":"Xyzzy neobstojeca ulica 999, Nikjer"}' "$MAJA";  check "unknown address -> 400" 400
call POST /rides "{\"pickupAddress\":\"Prešernov trg\",\"pickupLat\":46.0514,\"pickupLng\":14.5060,$AIRPORT,\"tariffId\":2}" "$MAJA"
check "manual ride with Night tariff" 201 '"tariff":"Night"'
RIDE_B=$(field id)
check_re "estimate range from 10% margin" 201 '"estimatedPriceMin":[0-9.]+,"estimatedPriceMax"'
[ "$(awk -v a="$(field estimatedPriceMin)" -v b="$(field estimatedPriceMax)" 'BEGIN { print (a < b) }')" = 1 ] \
  && { PASS=$((PASS + 1)); echo "  ok   min < max"; } || { FAIL=$((FAIL + 1)); echo "  FAIL min < max"; }
call POST /rides/$RIDE_A/assign '{"driverId":999}' "$MAJA";  check "unknown driver -> 400" 400
call POST /rides/$RIDE_A/assign "{\"driverId\":$ANA,\"vehicleId\":1}" "$MAJA"
check "driver without the category: warning" 200 '"name":"Speaks German"'
check_absent "vehicle has Station wagon: no warning for it" 'Station wagon'
call POST /rides/$RIDE_A/assign '{"driverId":1,"vehicleId":1}' "$MAJA";  check "reassign to Janez: no warnings" 200 '"missingSpecialRequests":[]'
check "assign warns about the car's expired technical inspection" 200 '"documentNumber":"E2E-TP-1"'
call GET /rides/open '' "$MAJA";  check "open board shows the ride" 200 "\"id\":$RIDE_A,\"status\""
call POST /rides/$RIDE_A/pickup '' "$MAJA";  check "pickup" 204
call POST /rides/$RIDE_A/pickup '' "$MAJA";  check "pickup twice -> 409" 409
# passenger in the car: the destination can still change (route and estimate follow), but the ride can't be cancelled
call PUT /rides/$RIDE_A "{\"companyId\":$COMPANY,\"pickupAddress\":\"Prešernov trg, Ljubljana\",\"pickupLat\":46.0514,\"pickupLng\":14.5060,\"destinationAddress\":\"BTC City, Ljubljana\",\"destinationLat\":46.0661,\"destinationLng\":14.5446,\"passengers\":2}" "$MAJA"
check "new destination while picked up" 204
call GET /rides/$RIDE_A '' "$MAJA";  check_re "route recalculated to the new destination (under 10 km)" 200 '"routeDistanceKm":[0-9]\.'
KM=$(field routeDistanceKm)  # the final price below is computed from the new route
check "still picked up" 200 '"status":"PickedUp"'
call POST /rides/$RIDE_A/cancel '{"reason":"test"}' "$MAJA";  check "passenger in the car: can't cancel" 409
call POST /rides/$RIDE_A/complete '{"waitMinutes":6}' "$MAJA";  check "complete" 200 '"status":"Completed"'
check "commission frozen on completion (global 20 %)" 200 '"commissionPercent":20'
check_near "final = (2.5 + km * 1.2 + 6 min * 15/h) - 10%" "$(field finalPrice)" "$(awk -v k="$KM" 'BEGIN { print (2.5 + k * 1.2 + 1.5) * 0.9 }')"
call PUT /rides/$RIDE_A "{\"pickupAddress\":\"Prešernov trg\",\"passengers\":1}" "$MAJA";  check "completed ride can't be changed" 409
call PUT /rides/$RIDE_A/final '{"finalPrice":30}' "$MAJA";   check "dispatcher can't correct final price" 403
call PUT /rides/$RIDE_A/final '{"finalPrice":30,"finalDistanceKm":28}' "$ADMIN";  check "supervisor corrects final price" 204
call POST /rides/$RIDE_B/cancel '{"reason":"Client called back"}' "$MAJA";  check "cancel" 204
call POST /rides/$RIDE_B/cancel '{"reason":"again"}' "$MAJA";               check "cancel twice -> 409" 409
call GET /rides/open '' "$MAJA";  check_absent "finished rides leave the board" "\"id\":$RIDE_A,\"status\""


echo "Ride search"
call GET "/rides?search=Letali" '' "$MAJA";         check "text search in destination" 200 "\"id\":$RIDE_B,"
check_absent "ride with another destination not found" "\"id\":$RIDE_A,\"status\""
call GET "/rides?search=%23$RIDE_A" '' "$MAJA";     check "#id finds the ride" 200 '"total":1'
call GET "/rides?search=50%25_x" '' "$MAJA";        check "% and _ are matched literally" 200 '"total":0'
call GET "/rides?paymentTypeId=3" '' "$MAJA";       check "filter by payment type (invoice)" 200 "\"id\":$RIDE_A,"
check_absent "...not the other one" "\"id\":$RIDE_B,\"status\""
call GET "/rides?byPickup=true&status=Cancelled&from=$(date -u -d '-1 day' +%Y-%m-%d)" '' "$MAJA"
check "by pickup time + status" 200 '"total":1'
echo "Ride history (taxi_history database)"
call POST '/rides/archive-now?afterDays=0' '' "$MAJA";   check "dispatcher can't run archiving" 403
call POST '/rides/archive-now?afterDays=0' '' "$ADMIN";  check "finished rides archived" 200 '"archived":2'
call GET /rides/$RIDE_A '' "$MAJA";                      check "archived ride gone from main database" 404
FROM=$(date -u -d '-1 day' +%Y-%m-%d); TO=$(date -u -d '+1 day' +%Y-%m-%d)
call GET "/rides/history?from=$FROM&to=$TO" '' "$MAJA";  check "dispatcher can't read history" 403
call GET "/rides/history?from=$FROM&to=$TO" '' "$ADMIN"; check "history has both rides" 200 '"total":2'
check "names kept: driver" 200 '"driverName":"Janez Novak"'
check "names kept: vehicle, company" 200 '"vehicleRegistration":"LJAB123"'
check "special requests kept as names" 200 'Speaks German'
call GET "/rides/history?from=2020-01-01&to=2026-01-01" '' "$ADMIN";  check "history range over a year -> 400" 400
call POST '/rides/archive-now?afterDays=0' '' "$ADMIN";  check "archiving again moves nothing" 200 '"archived":0'
call GET "/rides/history?from=$FROM&to=$TO&status=Cancelled" '' "$ADMIN";  check "history: filter by status" 200 '"total":1'
call GET "/rides/history?from=$FROM&to=$TO&search=BTC" '' "$ADMIN";        check "history: text search" 200 '"total":1'

echo "Company statements (live + archived rides)"
MONTH=$(date +%Y-%m)
call GET "/statements?month=$MONTH" '' "$MAJA";   check "dispatcher can't see statements" 403
call GET "/statements?month=13-2026" '' "$ADMIN"; check "bad month -> 400" 400
call GET "/statements?month=$MONTH" '' "$ADMIN";  check "hotel: 1 completed ride (archived)" 200 '"rides":1,'
check_re "total = corrected final price" 200 '"total":30(\.0+)?[,}]'
call GET "/statements?month=$MONTH&delayedOnly=true" '' "$ADMIN";  check "hotel pays monthly" 200 '"delayedPayment":true'
call GET "/statements/$COMPANY?month=$MONTH" '' "$ADMIN";  check "statement lines" 200 "\"rideId\":$RIDE_A,"
check "archived line marked" 200 '"archived":true'
call GET "/statements/999?month=$MONTH" '' "$ADMIN";  check "unknown company -> 404" 404
for XLSX in "/statements/$COMPANY/xlsx?month=$MONTH" "/statements/xlsx?month=$MONTH"; do
  OUT=$(curl -s -o /tmp/e2e.xlsx -w '%{http_code} %{content_type} %{size_download}' "$BASE$XLSX" -H "Authorization: Bearer $ADMIN")
  read -r XCODE XTYPE XSIZE <<<"$OUT"
  if [ "$XCODE" = 200 ] && [[ "$XTYPE" == *spreadsheetml* ]] && [ "$XSIZE" -gt 2000 ] && [ "$(head -c 2 /tmp/e2e.xlsx)" = PK ]; then
    PASS=$((PASS + 1)); echo "  ok   Excel $XLSX"
  else FAIL=$((FAIL + 1)); echo "  FAIL Excel $XLSX - got $OUT"; fi
done

echo "Dashboard (live + archived rides)"
# RIDE_A: completed, final price corrected to 30, commission frozen at 20 %; RIDE_B: cancelled with no car = unhandled
call GET /stats/dashboard '' "$ADMIN"
check "successful rides counted from the archive" 200 '"successfulRides":1,'
check_re "total earnings = final price" 200 '"totalEarnings":30(\.0+)?,'
check_re "company earnings = 20 % commission" 200 '"companyEarnings":6(\.0+)?,'
check_re "driver earnings = the rest" 200 '"driverEarnings":24(\.0+)?,'
check_re "earnings by payment type (company default: invoice)" 200 '"Invoice":30(\.0+)?[,}]'
check_re "cancelled ride without a car counts as unhandled" 200 '"unhandled":1,'
check "booking channel: call center" 200 '"Call center":'
call GET /stats/dashboard '' "$MAJA";  check "dispatcher can't see the dashboard" 403
call GET '/stats/dashboard?from=2025-01-01&to=2026-06-01' '' "$ADMIN";  check "period over a year -> 400" 400
call GET '/stats/dashboard?from=2026-11-10&to=2026-11-01' '' "$ADMIN";  check "from after to -> 400" 400

echo "Car positions (fleet feed)"
call GET /units;                 check "units without login -> 401" 401
call GET /units/map-config;      check "map config is public" 200 '"tileUrl":'
CODE=$(curl -s -o /tmp/e2e_body -w '%{http_code}' "${BASE%/api}/map.html"); BODY=$(cat /tmp/e2e_body)
check "map page without login" 200 'leaflet'
call GET '/units/1/track?from=2026-01-01T00:00:00Z&to=2026-01-03T00:00:00Z' '' "$MAJA";  check "track over 24 h -> 400" 400
# the feed is a live outside server: wait for the first successful read, skip these checks if it is down
for i in $(seq 1 15); do call GET /units '' "$MAJA"; [[ "$BODY" == *'"feedOk":true'*'"feedId":'* ]] && break; sleep 2; done
if [[ "$BODY" == *'"feedOk":true'*'"feedId":'* ]]; then
  check "units listed with status names" 200 '"statusName":'
  FEED_ID=$(field feedId); TITLE=$(field title)
  call POST /vehicles "{\"registration\":\"E2E $TITLE\",\"vehicleNumber\":\"$TITLE\",\"make\":\"Toyota\",\"model\":\"Corolla\",\"seats\":4}" "$ADMIN"
  [ "$CODE" = 409 ] && CODE=201 # a vehicle with this number already exists (e.g. "7"), it matches as well
  check "vehicle with the unit's number ($TITLE)" 201
  call GET /units '' "$MAJA"
  check_re "unit $TITLE matched to the vehicle" 200 "\"feedId\":$FEED_ID,[^}]*\"vehicle\":\\{\"id\":[0-9]+"
  call GET "/units/$FEED_ID/track" '' "$MAJA";  check "track of the last hour saved" 200 '"lat":'

  echo "Nearest free cars (docker-compose demo cars: D1, D2, D6 free, D3 assigning)"
  call POST /vehicles '{"registration":"E2E D1","vehicleNumber":"D1","make":"Skoda","model":"Octavia","seats":4}' "$ADMIN"
  check "vehicle for demo car D1" 201;  D1_VEHICLE=$(field id)
  call POST /vehicles '{"registration":"E2E D3","vehicleNumber":"D3","make":"Skoda","model":"Octavia","seats":4}' "$ADMIN"
  check "vehicle for demo car D3" 201
  call POST /drivers "{\"name\":\"Demo\",\"surname\":\"Ena\",\"phone\":\"040 111 001\",\"defaultVehicleId\":$D1_VEHICLE}" "$ADMIN"
  check "driver of D1" 201;  D1_DRIVER=$(field id)
  call POST /rides '{"pickupAddress":"Prešernov trg","pickupLat":46.0514,"pickupLng":14.5060}' "$MAJA";  RIDE_N=$(field id)
  call GET /rides/$RIDE_N/nearest-units '' "$MAJA"
  check_re "free car D1 offered with its driver" 200 "\"title\":\"D1\",[^]]*\"driver\":\\{\"id\":$D1_DRIVER"
  check_re "ranked by driving time (OSRM)" 200 '"etaMin":[0-9]+,"byRoad":true'
  check_absent "car that isn't free (D3) not offered" '"title":"D3"'
  check_absent "free car without a vehicle (D2) not offered" '"title":"D2"'
  # order form: nearest cars to a point, only those that meet ALL ticked special requests
  NEAR='/units/nearest?lat=46.0514&lng=14.5060&limit=10'
  call GET "$NEAR" '' "$MAJA";  check "order form: nearest cars to the pickup include D1" 200 '"title":"D1"'
  call GET "$NEAR&categoryIds=$CAT_VEH" '' "$MAJA";  check_absent "Station wagon requested: D1 (none) left out" '"title":"D1"'
  call PUT /vehicles/$D1_VEHICLE/categories "[$CAT_VEH]" "$ADMIN";  check "D1 becomes a Station wagon" 204
  call GET "$NEAR&categoryIds=$CAT_VEH" '' "$MAJA";  check "Station wagon requested: D1 offered" 200 '"title":"D1"'
  call GET "$NEAR&categoryIds=$CAT_VEH&categoryIds=$CAT_DRV" '' "$MAJA";  check_absent "plus Speaks German: D1's driver lacks it" '"title":"D1"'
  call GET '/units/nearest?lat=123&lng=14.5' '' "$MAJA";  check "nearest to an invalid point -> 400" 400
  call POST /rides/$RIDE_N/assign "{\"driverId\":$D1_DRIVER}" "$MAJA";  check "assign D1's driver (default vehicle)" 200
  call GET /rides/$RIDE_N/nearest-units '' "$MAJA";  check_absent "busy car (D1) no longer offered" '"title":"D1"'
  call POST /rides/$RIDE_N/cancel '{}' "$MAJA";       check "cancel the ride" 204
  call GET /rides/$RIDE_N/nearest-units '' "$MAJA";  check "nearest cars for a cancelled ride -> 409" 409
else
  echo "  skip feed checks: the position feed is not reachable"
fi

echo "Dispatcher app"
page() { CODE=$(curl -s -o /tmp/e2e_body -w '%{http_code}' "${BASE%/api}$1"); BODY=$(cat /tmp/e2e_body); }
page /dispatch/;            check "dispatcher app at /dispatch/ without login" 200 '<div id="root">'
page /dispatch/map;         check "map window (second monitor) serves the app" 200 '<div id="root">'
page /dispatch/admin;       check "admin page serves the app" 200 '<div id="root">'
page /dispatch/dashboard;   check "dashboard page serves the app" 200 '<div id="root">'
page /dispatch/rides/42;    check "deep link serves the app" 200 '<div id="root">'
page /dispatch;             check "/dispatch without slash serves the app" 200 '<div id="root">'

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
