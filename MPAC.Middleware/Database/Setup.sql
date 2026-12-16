-- Jalankan sekali (aman diulang). Database: MachineDataControl
USE MachineDataControl;
GO

-- 1) Parameter bisa di-nonaktifkan dari UI
IF COL_LENGTH('dbo.MachineParameter','IsActive') IS NULL
    ALTER TABLE dbo.MachineParameter
    ADD IsActive BIT NOT NULL CONSTRAINT DF_MachineParameter_IsActive DEFAULT 1;
GO

-- 2) Port PLC = port Host-Link (8501), bukan 8500
UPDATE dbo.MachineMaster SET PortNumber = 8501 WHERE PortNumber = 8500;
GO

-- 3) Setting dinamis (diedit dari UI -> tab System Settings)
IF OBJECT_ID('dbo.SystemSetting','U') IS NULL
CREATE TABLE dbo.SystemSetting (
    SettingKey   VARCHAR(100)  NOT NULL CONSTRAINT PK_SystemSetting PRIMARY KEY,
    SettingValue VARCHAR(500)  NULL,
    Description  VARCHAR(300)  NULL
);
GO

INSERT INTO dbo.SystemSetting (SettingKey, SettingValue, Description)
SELECT v.k, v.v, v.d
FROM (VALUES
  ('PollingIntervalMs',       '1000', 'Interval cek WriteValue vs ReadValue (ms), min 200'),
  ('VerificationIntervalMin', '15',   'Interval verifikasi aktual PLC (menit), 0 = nonaktif'),
  ('LogRetentionDay',         '30',   'Log lebih lama dari ini dihapus otomatis (hari), 0 = jangan hapus'),
  ('PlcConnectTimeoutMs',     '3000', 'Timeout connect ke PLC (ms)'),
  ('PlcReadTimeoutMs',        '3000', 'Timeout baca/tulis ke PLC (ms)'),
  ('RetryDelaySec',           '30',   'Jeda retry setelah PLC offline / parameter gagal (detik)')
) v(k, v, d)
WHERE NOT EXISTS (SELECT 1 FROM dbo.SystemSetting s WHERE s.SettingKey = v.k);
GO

-- 4) Log
IF OBJECT_ID('dbo.MachineLog','U') IS NULL
BEGIN
    CREATE TABLE dbo.MachineLog (
        LogID       BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MachineLog PRIMARY KEY,
        LogTime     DATETIME     NOT NULL CONSTRAINT DF_MachineLog_LogTime DEFAULT GETDATE(),
        MachineID   INT          NULL,
        ParameterID INT          NULL,
        DMAddress   VARCHAR(20)  NULL,
        LogType     VARCHAR(20)  NOT NULL,   -- SUCCESS | ERROR | ABNORMAL | INFO
        OldValue    INT          NULL,
        NewValue    INT          NULL,
        Message     VARCHAR(500) NULL
    );
    CREATE INDEX IX_MachineLog_LogTime ON dbo.MachineLog (LogTime);
    CREATE INDEX IX_MachineLog_Machine ON dbo.MachineLog (MachineID, LogID);
END
GO
