PRAGMA foreign_keys = ON;
CREATE TABLE Enums (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    description TEXT DEFAULT ''
);
CREATE TABLE EnumItems (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    enum_id INTEGER NOT NULL REFERENCES Enums(id) ON DELETE CASCADE,
    key TEXT NOT NULL,
    caption TEXT NOT NULL,
    sort_order INTEGER DEFAULT 0,
    UNIQUE(enum_id, key)
);
CREATE TABLE InsertUGO (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    parent_id INTEGER REFERENCES InsertUGO(id) ON DELETE SET NULL,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    ugo_svg TEXT DEFAULT '',
    ugo_dxf TEXT DEFAULT '',
    codezcad TEXT DEFAULT '',
    sort_order INTEGER DEFAULT 0
);
CREATE TABLE CadTemplates (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    system_type TEXT NOT NULL CHECK (system_type IN ('Device', 'Cable', 'SuperLine', 'Other')),
    ugo_id INTEGER REFERENCES InsertUGO(id) ON DELETE SET NULL,
    codezcad TEXT DEFAULT '',
    description TEXT DEFAULT ''
);
CREATE TABLE Parameters (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    unit TEXT DEFAULT '',
    data_type TEXT NOT NULL CHECK (data_type IN ('int', 'float', 'string', 'bool', 'enum')),
    enum_id INTEGER REFERENCES Enums(id) ON DELETE SET NULL,
    description TEXT DEFAULT ''
);
CREATE TABLE TemplateParameters (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    template_id INTEGER NOT NULL REFERENCES CadTemplates(id) ON DELETE CASCADE,
    parameter_id INTEGER NOT NULL REFERENCES Parameters(id) ON DELETE CASCADE,
    codezcad TEXT NOT NULL,
    default_value TEXT DEFAULT '',
    formula TEXT DEFAULT '',
    sort1 INTEGER DEFAULT 0,
    sort2 INTEGER DEFAULT 0,
    UNIQUE(template_id, parameter_id)
);
CREATE TABLE Categories (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    parent_id INTEGER REFERENCES Categories(id) ON DELETE SET NULL,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    default_template_id INTEGER REFERENCES CadTemplates(id) ON DELETE SET NULL,
    sort_order INTEGER DEFAULT 0
);
CREATE TABLE CategoryParameters (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    category_id INTEGER NOT NULL REFERENCES Categories(id) ON DELETE CASCADE,
    parameter_id INTEGER NOT NULL REFERENCES Parameters(id) ON DELETE CASCADE,
    is_required BOOLEAN DEFAULT 0,
    sort_order INTEGER DEFAULT 0,
    UNIQUE(category_id, parameter_id)
);
CREATE TABLE Series (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    category_id INTEGER NOT NULL REFERENCES Categories(id) ON DELETE RESTRICT,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    manufacturer TEXT DEFAULT '',
    default_template_id INTEGER REFERENCES CadTemplates(id) ON DELETE SET NULL,
    sort_order INTEGER DEFAULT 0
);
CREATE TABLE Devices (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    category_id INTEGER NOT NULL REFERENCES Categories(id) ON DELETE RESTRICT,
    series_id INTEGER REFERENCES Series(id) ON DELETE SET NULL,
    template_id INTEGER REFERENCES CadTemplates(id) ON DELETE SET NULL,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    manufacturer TEXT DEFAULT '',
    model TEXT DEFAULT '',
    unit TEXT DEFAULT 'шт',
    sort_order INTEGER DEFAULT 0
);
CREATE TABLE DeviceParameters (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    device_id INTEGER NOT NULL REFERENCES Devices(id) ON DELETE CASCADE,
    parameter_id INTEGER NOT NULL REFERENCES Parameters(id) ON DELETE CASCADE,
    value_int INTEGER,
    value_float REAL,
    value_string TEXT,
    value_bool BOOLEAN,
    value_enum_id INTEGER REFERENCES EnumItems(id) ON DELETE SET NULL,
    UNIQUE(device_id, parameter_id)
);
CREATE TABLE FileType (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    code TEXT NOT NULL UNIQUE,
    name TEXT NOT NULL,
    description TEXT DEFAULT ''
);
CREATE TABLE FileSeries (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    series_id INTEGER NOT NULL REFERENCES Series(id) ON DELETE CASCADE,
    file_type_id INTEGER NOT NULL REFERENCES FileType(id) ON DELETE RESTRICT,
    title TEXT DEFAULT '',
    file_name TEXT NOT NULL,
    file_path TEXT NOT NULL,
    is_primary BOOLEAN DEFAULT 0
);
CREATE TABLE FileDevice (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    device_id INTEGER NOT NULL REFERENCES Devices(id) ON DELETE CASCADE,
    file_type_id INTEGER NOT NULL REFERENCES FileType(id) ON DELETE RESTRICT,
    title TEXT DEFAULT '',
    file_name TEXT NOT NULL,
    file_path TEXT NOT NULL,
    is_primary BOOLEAN DEFAULT 0
);
CREATE TABLE SelDevicesSet (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    source_type TEXT NOT NULL CHECK (source_type IN ('column', 'parameter')),
    column_name TEXT DEFAULT '',
    parameter_id INTEGER REFERENCES Parameters(id) ON DELETE CASCADE,
    caption TEXT NOT NULL,
    codezcad TEXT DEFAULT '',
    is_visible BOOLEAN DEFAULT 1,
    sort_order INTEGER DEFAULT 0
);
CREATE TABLE SelDevices (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    device_id INTEGER NOT NULL REFERENCES Devices(id) ON DELETE RESTRICT,
    quantity REAL NOT NULL DEFAULT 1,
    note TEXT DEFAULT '',
    sort_order INTEGER DEFAULT 0
);
CREATE TABLE SYSTEM (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    param TEXT NOT NULL UNIQUE,
    value TEXT DEFAULT ''
);
CREATE INDEX idx_categories_parent ON Categories(parent_id);
CREATE INDEX idx_series_category ON Series(category_id);
CREATE INDEX idx_devices_category ON Devices(category_id);
CREATE INDEX idx_devices_series ON Devices(series_id);
CREATE INDEX idx_dev_params_device ON DeviceParameters(device_id);
CREATE INDEX idx_dev_params_param ON DeviceParameters(parameter_id);
CREATE INDEX idx_tpl_params_tpl ON TemplateParameters(template_id);
CREATE VIEW v_DeviceFullParameters AS
SELECT
    d.id AS device_id,
    d.code AS device_code,
    d.name AS device_name,
    p.id AS parameter_id,
    p.code AS parameter_code,
    p.name AS parameter_name,
    p.unit AS parameter_unit,
    p.data_type,
    COALESCE(
        CAST(dp.value_int AS TEXT),
        CAST(dp.value_float AS TEXT),
        dp.value_string,
        CASE WHEN dp.value_bool IS NOT NULL THEN CASE WHEN dp.value_bool = 1 THEN 'true' ELSE 'false' END END,
        ei.caption,
        tp.default_value
    ) AS effective_value,
    ei.key AS enum_key
FROM Devices d
JOIN Categories c ON c.id = d.category_id
LEFT JOIN Series s ON s.id = d.series_id
LEFT JOIN CadTemplates ct ON ct.id = COALESCE(d.template_id, s.default_template_id, c.default_template_id)
JOIN CategoryParameters cp ON cp.category_id = c.id
JOIN Parameters p ON p.id = cp.parameter_id
LEFT JOIN DeviceParameters dp ON dp.device_id = d.id AND dp.parameter_id = p.id
LEFT JOIN EnumItems ei ON ei.id = dp.value_enum_id
LEFT JOIN TemplateParameters tp ON tp.template_id = ct.id AND tp.parameter_id = p.id;
