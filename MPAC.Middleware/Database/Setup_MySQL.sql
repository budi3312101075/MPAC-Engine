-- Schema sesuai ERD (database: machine_data_control). Aman diulang: CREATE TABLE IF NOT EXISTS.
-- Kalau tabel sudah ada dari ORM/website, script ini tidak mengubah apa pun.
-- ASUMSI: id = VARCHAR(36) berisi UUID (aplikasi membuat id baru dengan Guid), is_active = TINYINT(1).
CREATE DATABASE IF NOT EXISTS machine_data_control CHARACTER SET utf8mb4;
USE machine_data_control;

CREATE TABLE IF NOT EXISTS machine_master (
  id          VARCHAR(36)  NOT NULL PRIMARY KEY,
  model       VARCHAR(100) NULL,
  `process`   VARCHAR(100) NULL,
  line        VARCHAR(100) NULL,
  created_by  VARCHAR(100) NULL,
  created_at  DATETIME     NULL,
  updated_by  VARCHAR(100) NULL,
  updated_at  DATETIME     NULL
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `process` (
  id                VARCHAR(36)  NOT NULL PRIMARY KEY,
  cell              VARCHAR(100) NULL,
  ip_address        VARCHAR(50)  NULL,
  port_number       INT          NOT NULL DEFAULT 8501,   -- port Host-Link KV-7500
  is_active         TINYINT(1)   NOT NULL DEFAULT 1,
  id_machine_master VARCHAR(36)  NOT NULL,
  created_by        VARCHAR(100) NULL,
  created_at        DATETIME     NULL,
  updated_by        VARCHAR(100) NULL,
  updated_at        DATETIME     NULL,
  INDEX ix_process_master (id_machine_master),
  CONSTRAINT fk_process_master FOREIGN KEY (id_machine_master) REFERENCES machine_master(id)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS `parameter` (
  id                VARCHAR(36)  NOT NULL PRIMARY KEY,
  `name`            VARCHAR(200) NOT NULL,
  dm_address        VARCHAR(20)  NOT NULL,
  data_type         VARCHAR(10)  NOT NULL DEFAULT 'U',    -- U / S / D / L
  write_value       INT          NULL,                    -- standard
  write_time        DATETIME     NULL,
  read_value        INT          NULL,                    -- aktual dari PLC
  read_time         DATETIME     NULL,
  verification_time DATETIME     NULL,
  lower_limit       INT          NOT NULL DEFAULT 0,
  upper_limit       INT          NOT NULL DEFAULT 65535,
  sync_status       VARCHAR(20)  NULL,                    -- SYNC / PENDING / ERROR / ABNORMAL / UNSET
  is_active         TINYINT(1)   NOT NULL DEFAULT 1,
  id_process        VARCHAR(36)  NOT NULL,
  created_by        VARCHAR(100) NULL,
  created_at        DATETIME     NULL,
  updated_by        VARCHAR(100) NULL,
  updated_at        DATETIME     NULL,
  INDEX ix_parameter_process (id_process),
  CONSTRAINT fk_parameter_process FOREIGN KEY (id_process) REFERENCES `process`(id)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS history_parameter (
  id           VARCHAR(36)  NOT NULL PRIMARY KEY,
  reason       VARCHAR(255) NULL,
  old_value    INT          NULL,
  new_value    INT          NULL,
  id_parameter VARCHAR(36)  NOT NULL,
  created_by   VARCHAR(100) NULL,
  created_at   DATETIME     NULL,
  INDEX ix_history_parameter (id_parameter),
  CONSTRAINT fk_history_parameter FOREIGN KEY (id_parameter) REFERENCES `parameter`(id)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS machine_log (
  id                VARCHAR(36)  NOT NULL PRIMARY KEY,
  log_type          VARCHAR(20)  NOT NULL,                -- SUCCESS / ERROR / ABNORMAL / INFO
  message           VARCHAR(255) NULL,
  dc_date           DATETIME     NULL,
  old_value         INT          NULL,
  new_value         INT          NULL,
  id_machine_master VARCHAR(36)  NULL,
  id_parameter      VARCHAR(36)  NULL,
  INDEX ix_log_date (dc_date),
  INDEX ix_log_master (id_machine_master),
  CONSTRAINT fk_log_master    FOREIGN KEY (id_machine_master) REFERENCES machine_master(id) ON DELETE SET NULL,
  CONSTRAINT fk_log_parameter FOREIGN KEY (id_parameter)      REFERENCES `parameter`(id)    ON DELETE SET NULL
) ENGINE=InnoDB;
