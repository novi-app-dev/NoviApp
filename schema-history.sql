CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    migration_id character varying(150) NOT NULL,
    product_version character varying(32) NOT NULL,
    CONSTRAINT pk___ef_migrations_history PRIMARY KEY (migration_id)
);

START TRANSACTION;
CREATE TABLE ride_history (
    id bigint NOT NULL,
    ride_at timestamp with time zone NOT NULL,
    status character varying(20) NOT NULL,
    source character varying(10) NOT NULL,
    call_id bigint,
    phone_number_id integer,
    phone text,
    client_id integer,
    client_name text,
    company_id integer,
    company_name text,
    passenger_name text,
    passenger_phone text,
    passengers smallint NOT NULL,
    pickup_address text NOT NULL,
    pickup_lat numeric(9,6),
    pickup_lng numeric(9,6),
    destination_address text,
    destination_lat numeric(9,6),
    destination_lng numeric(9,6),
    pickup_at timestamp with time zone,
    route_distance_km numeric(8,2),
    route_duration_min integer,
    tariff_id integer NOT NULL,
    tariff_name text NOT NULL,
    payment_type_id integer,
    payment_type_name text,
    discount_percent numeric(5,2),
    signature_required boolean NOT NULL,
    estimated_price_min numeric(10,2),
    estimated_price_max numeric(10,2),
    final_price numeric(10,2),
    final_distance_km numeric(8,2),
    wait_minutes integer,
    driver_id integer,
    driver_name text,
    driver_number text,
    vehicle_id integer,
    vehicle_registration text,
    assigned_at timestamp with time zone,
    picked_up_at timestamp with time zone,
    completed_at timestamp with time zone,
    cancelled_at timestamp with time zone,
    cancelled_by_id integer,
    cancelled_by_name text,
    cancel_reason text,
    note text,
    special_requests text[] NOT NULL,
    created_by_id integer NOT NULL,
    created_by_name text,
    created_at timestamp with time zone NOT NULL,
    updated_by_id integer,
    updated_by_name text,
    updated_at timestamp with time zone,
    archived_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_ride_history PRIMARY KEY (id, ride_at)
) PARTITION BY RANGE (ride_at);

CREATE INDEX ix_ride_history_client_id ON ride_history (client_id);

CREATE INDEX ix_ride_history_company_id ON ride_history (company_id);

CREATE INDEX ix_ride_history_driver_id ON ride_history (driver_id);

CREATE INDEX ix_ride_history_phone ON ride_history (phone);

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261112095358_InitialHistory', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD assign_distance_m integer;

ALTER TABLE ride_history ADD commission_percent numeric(5,2);

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261116132434_HistoryCommission', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD stand_id integer;

ALTER TABLE ride_history ADD stand_name character varying(100);

ALTER TABLE ride_history ADD zone_id integer;

ALTER TABLE ride_history ADD zone_name character varying(100);

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261118075721_HistoryZones', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD stops text[] NOT NULL DEFAULT ARRAY[]::text[];

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261123141206_HistoryStops', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD call_answered_at timestamp with time zone;

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261123160621_HistoryCallAnsweredAt', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD commission_amount numeric(10,2);

ALTER TABLE ride_history ADD discount_amount numeric(10,2);

ALTER TABLE ride_history ADD driver_monthly_payment boolean;

ALTER TABLE ride_history ADD full_price numeric(10,2);

ALTER TABLE ride_history ADD net_price numeric(10,2);

ALTER TABLE ride_history ADD vat_amount numeric(10,2);

ALTER TABLE ride_history ADD vat_percent numeric(5,2);

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261202074018_HistoryRidePayment', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD mail_language character varying(2);

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261209081944_HistoryMailLanguage', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD mobile_user_id integer;

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261210085929_HistoryMobileUser', '10.0.16');

COMMIT;

START TRANSACTION;
ALTER TABLE ride_history ADD arrived_at timestamp with time zone;

INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
VALUES ('20261214103812_HistoryArrived', '10.0.16');

COMMIT;

