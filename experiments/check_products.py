"""Focused importer and search-plan checks. Run from the repository root."""
import sqlite3
import sys
import tempfile
from contextlib import closing
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'catalog'))
from import_products import register
from combitech import catalog, product_url


def rows(path, sql):
    with closing(sqlite3.connect(path)) as db:
        return db.execute(sql).fetchall()


with tempfile.TemporaryDirectory() as temp:
    root = Path(temp)
    register(root, catalog())
    dkc = root / 'manufacturers/dkc.sqlite'
    assert product_url('LL5010HDZ') == 'https://www.dkc.ru/ru/catalog/14/ll5010hdz/'
    for table in ('Device', 'DeviceParameters', 'DeviceGeometry', 'DeviceCompatibility',
                  'DeviceBOM', 'JointConsumption', 'FormConsumption'):
        article = {
            'Device': 'article',
            'DeviceParameters': '(SELECT article FROM Device WHERE id=device)',
            'DeviceGeometry': '(SELECT article FROM Device WHERE id=device)',
            'DeviceCompatibility': 'substr(target,5)',
        }.get(table, 'substr(component,5)')
        assert not rows(dkc, f"""SELECT source FROM {table}
            WHERE source IS NOT 'https://www.dkc.ru/ru/catalog/14/' || lower({article}) || '/'"""), table
    assert not rows(dkc, """SELECT article FROM Device WHERE name IS NULL OR name NOT GLOB '*[А-Яа-яЁё]*'
        OR description IS NULL OR description=''""")
    assert rows(dkc, "SELECT name FROM Device WHERE article='35262'")[0][0].startswith('Перфорированный лоток')
    for clause, index in [
        ("manufacturer='DKC' AND article='36014'", 'manufacturer=? AND article=?'),
        ("series='S5' AND deviceType='DPT'", 'series_type'),
        ("manufacturer='DKC' AND width=100 AND height=50", 'dimensions'),
        ("family='S5' AND generator='straight'", 'family_generator')
    ]:
        plan = rows(dkc, 'EXPLAIN QUERY PLAN SELECT * FROM Device WHERE '+clause+' ORDER BY article LIMIT 25')
        assert index in str(plan), plan
    assert not rows(dkc, "SELECT article FROM Device WHERE article LIKE 'DEMO-%'")
    assert not rows(dkc, """SELECT target FROM DeviceCompatibility WHERE target NOT IN
        (SELECT manufacturer||':'||article FROM Device)""")
    assert not rows(dkc, """SELECT component FROM DeviceBOM WHERE component NOT IN
        (SELECT manufacturer||':'||article FROM Device)""")
    with closing(sqlite3.connect(root/'manufacturers/legacy.sqlite')) as db:
        db.execute('CREATE TABLE Devices(id INTEGER)')
    try:
        register(root, dict(code='LEGACY', name='Legacy', version='1'))
    except ValueError as error:
        assert 'Invalid product database' in str(error)
    else:
        raise AssertionError('Overwrote incompatible database')
    stamp = dkc.stat().st_mtime_ns
    item = dict(article='36014', name='Fixture', verified=True, source='test', width=120,
                parameters=[dict(key='profile', value='test', type='text', unit='', verified=True)],
                geometry=[dict(kind='external', format='STEP', filePath='https://example.org/model', verified=True)],
                bom=[dict(component='DKC:37501', quantity=2, included=True, verified=True)],
                compatibility=[dict(target='DKC:36014', type='OTHER', condition=['width'], verified=True)])
    supplier = dict(code='TEST', name='Test', version='1', devices=[item])
    register(root, supplier)
    other = root / 'manufacturers/test.sqlite'
    item.update(verified=False, width=240)
    for key in ('parameters','geometry','bom','compatibility'):
        item[key][0]['verified'] = False
    item['parameters'][0]['value'] = 'unknown'
    item['bom'][0]['quantity'] = 8
    item['geometry'][0]['filePath'] = 'unconfirmed'
    item['compatibility'][0]['condition'] = []
    register(root, supplier)
    assert rows(other, 'SELECT width FROM Device') == [(120,)]
    assert rows(other, 'SELECT value FROM DeviceParameters') == [('test',)]
    assert rows(other, 'SELECT quantity FROM DeviceBOM') == [(2,)]
    assert rows(other, 'SELECT filePath FROM DeviceGeometry') == [('https://example.org/model',)]
    assert rows(other, 'SELECT condition FROM DeviceCompatibility') == [('["width"]',)]
    item.update(verified=True, active=False)
    register(root, supplier)
    assert rows(other, 'SELECT width,active FROM Device') == [(240,0)]
    register(root, dict(code='SW', name='Test', kind='equipment', version='1',
                        devices=[dict(article='36014',source='test',ratings=dict(voltage=230,poles=2))]))
    assert rows(root/'equipment/equipment.sqlite','SELECT voltage,poles FROM ElectricalRatings') == [(230,2)]
    assert dkc.stat().st_mtime_ns == stamp
    print('OK isolated updates, cross-file keys, protected values, electrical ratings, indexed search')
