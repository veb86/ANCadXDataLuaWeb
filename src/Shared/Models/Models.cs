using System.Collections.Generic;

namespace ANcadXDataLuaWeb.Shared;

// Names match the wire format and the detached Lua tables.
public sealed class DeviceDto
{
    public long id, categoryId, sortOrder;
    public long? seriesId, templateId;
    public string code, name, manufacturer, model, unit;
    public ParameterDto[] parameters;
    public Metadata template, symbol;
    public Metadata[] templateParameters, files;
    public Metadata[] enums;
}

public sealed class ParameterDto
{
    public long id;
    public long? enumId;
    public string code, name, unit, dataType, enumKey, effectiveValue;
    public object value;
}

// Extensible rows for database-defined metadata and specification columns.
public sealed class Metadata : Dictionary<string, object> { }

public sealed class SelectionItem
{
    public long deviceId;
    public double quantity;
    public string note;
    public Metadata cells;
}

public sealed class Specification
{
    public Metadata[] columns;
    public SelectionItem[] items;
}

public sealed class DwgEntityDto
{
    public string handle, template;
    public object xdata;
    public Metadata attributes = new();
    public string[] writable;
}

public sealed class PendingChangeDto
{
    public string handle, key, block;
    public object value;
}
