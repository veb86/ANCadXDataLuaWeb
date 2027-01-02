"""DKC Combitech, edition 13. Table keys are PDF page numbers, not print folios."""
import csv
import json
from pathlib import Path

here = Path(__file__).parent


def product_url(article):
    return f'https://www.dkc.ru/ru/catalog/14/{article.lower()}/'


def param(key, value, unit='мм'):
    text = isinstance(value, str)
    return dict(key=key, value=value, type='text' if text else 'number',
                unit='' if text else unit, verified=True)


def link(article, kind, family, page, *fields):
    return dict(target='DKC:'+article, type=kind, source=product_url(article),
                condition=fields, verified=True)


def kit(page, **counts):
    return [dict(component='DKC:'+code, quantity=n, included=True, verified=True,
                 source=product_url(code)) for code,n in counts.items()]


# F5, p. 25. Number of sets #1 and additional screwless clamps for each section.
wire_joints = {
    50: {50:(2,0),100:(3,0),150:(3,1),200:(3,1),300:(4,1),400:(4,2),500:(4,2),600:(5,2)},
    80: {80:(3,0),100:(3,1),150:(3,1),200:(3,1),300:(4,2),400:(4,2),500:(5,2),600:(5,2)},
    100: {100:(3,1),150:(3,1),200:(3,1),300:(4,2),400:(5,2),500:(5,2),600:(5,2)}
}


def norm(connection, code, quantity, family, page):
    return dict(connection=connection, component='DKC:'+code, quantity=quantity,
                verified=True, source=product_url(code))


sheet = {
    33: ('CPO 90°', 'elbow_h90', 100, 90), 34: ('CPO 45°', 'elbow_h45', 150, 45),
    35: ('CS 90°', 'elbow_v_inner', 115, 90), 36: ('CS 45°', 'elbow_v_inner', 150, 45),
    37: ('CD 90°', 'elbow_v_outer', 190, 90), 38: ('CD 45°', 'elbow_v_outer', 240, 45),
    41: ('CPO 0–45°', 'adjustable_elbow', None, None),
    42: ('CDSD', 'elbow_v_outer', None, 90), 43: ('CDSS', 'elbow_v_outer', None, 90),
    44: ('CSSD', 'elbow_v_inner', None, 90), 45: ('CSSS', 'elbow_v_inner', None, 90),
    46: ('DPT', 'tee_h', 100, None), 48: ('DPX', 'cross', 100, None),
    49: ('TD', 'tee_v', 100, None), 50: ('TDS', 'tee_v', 100, None),
    51: ('TDSA', 'tee_v', 100, None), 52: ('TDSR', 'tee_v', 100, None),
    56: ('RRC', 'reducer', None, None)
}
# Keep the short type codes used by the geometry generator.
sheet_titles = {
    'elbow_h90': 'Горизонтальный угол', 'elbow_h45': 'Горизонтальный угол',
    'elbow_v_inner': 'Внутренний вертикальный угол', 'elbow_v_outer': 'Внешний вертикальный угол',
    'adjustable_elbow': 'Регулируемый угол', 'tee_h': 'Т-образный ответвитель',
    'tee_v': 'Вертикальный Т-образный ответвитель', 'cross': 'Крестовина', 'reducer': 'Редукция'
}
ladder = {
    18: ('Горизонтальный угол 45º R300','elbow_h45',300,45),
    19: ('Горизонтальный угол 45º R600','elbow_h45',600,45),
    20: ('Горизонтальный угол 90º R300','elbow_h90',300,90),
    21: ('Горизонтальный угол 90º R600','elbow_h90',600,90),
    22: ('Т-образный ответвитель R300','tee_h',300,None), 23: ('Крестовина R300','cross',300,None),
    24: ('Шарнирный вертикальный угол','hinge_elbow',None,None)
}


def product(row, hdz):
    family, page = row['family'], int(row['page'])
    w,h = int(row['width']),int(row['height'])
    code = row['hdz' if hdz else 'article']
    coating = 'HDZ' if hdz else 'Тип 1' if family=='F5' else 'Сендзимир'
    profile, connection = dict(S5=('sheet','GTO'), L5=('ladder','GTO LI'), F5=('wire','CM000511'))[family]
    params = [param('profile',profile), param('connectionType',connection)]
    d = dict(article=code, series=family, family=family, material='Сталь', coating=coating,
             width=w,height=h,verified=True, source=product_url(code),parameters=params,
             compatibility=[], category='Лотки' if page<14 else 'Фасонные элементы')
    if row['length']:
        d['length'] = int(row['length'])
    if row['second']:
        params.append(param('width2',int(row['second'])))
    if page<14:
        t = float(row['thickness'])
        name = {'S5':'Перфорированный лоток' if page<11 else 'Неперфорированный лоток',
                'L5':'Лестничный лоток','F5':'Проволочный лоток'}[family]
        d.update(generator='straight',deviceType=name)
        if family=='F5':
            params.extend([param('wireDiameter',t),param('meshWidth',50),param('meshPitch',100)])
            if not hdz:
                sets,clamps=wire_joints[h][w]
                d['joints']=[norm('CM000511','CM000511',sets,'F5',25),
                             norm('FC37304','FC37304',2,'F5',25)]
                if clamps:
                    d['joints'].append(norm('FC37304','FC37307',clamps,'F5',25))
                for target in ('FC37304','FC37306','FC34247','CM000511'):
                    d['compatibility'].append(link(target,'TRAY_CONNECTOR','F5',25))
        else:
            d['thickness']=t
        if family=='S5':
            d['perforated']=page<11
            if not hdz:
                d['joints']=[norm('male-female',part,3 if h==50 else 5,'S5',105)
                             for part in ('CM010610','CM100600')]
    elif page==40:
        name='Телескопический расширитель'
        d.update(generator='extension',deviceType=name,
                 description='Толщина стенки не проверена. Для схемы укажите проектное значение. '
                             'Ограничения по исполнению, пролёту и дополнительной опоре см. на стр. 40.')
        params.extend([param('bodyWidth',w-2),param('bodyHeight',h-9)])
    else:
        name,gen,r,angle=(sheet if family=='S5' else ladder)[page]
        d.update(generator=gen,deviceType=name,radius=r,angle=angle,
                 thickness=1.2 if family=='L5' else 1 if page in (42,44,45) else 0.8)
        if page in (42,43,44,45):
            d['radius']=189-h if page<44 else 180-h
            params.append(param('roll',90 if page in (42,44) else -90,'°'))
        if page in (33,35,46,48,20,21,22,23):
            params.append(param('tail',{33:30,35:15,46:30,48:30,20:173,21:173,22:172,23:172}[page]))
        if page==41:
            params.append(param('maxAngle',45,'°'))
            if not hdz:
                n=6 if h==50 else 10
                d['bom']=kit(93,CM010610=n,CM100600=n)
        if page==24:
            d['length']=770
        # p. 88 repeats 36046 at B=600, so 36047 has no confirmed kit.
        if page in (33,34,46) and not hdz and code!='36047':
            plate={50:'37301',80:'37303',100:'37305'}[h]
            n=3 if page==46 else 2
            count=n*(6 if h==50 else 10)
            d['bom']=kit(93 if page==46 else 88,CM010610=count,CM100600=count,
                         **{plate:2*n,'37501':n})
    if family=='L5':
        params.extend([param('rungPitch',250),param('rungWidth',37),param('rungThickness',1)])
    if family == 'S5' and page in sheet:
        name = sheet_titles[gen] + ' ' + name
    d['name']=f'{name} {w}×{h}'
    d['geometry']=[dict(kind='parametric',generator=d['generator'],verified=False)]
    return d


def catalog():
    data=json.loads((here/'dkc.json').read_text(encoding='utf8'))
    devices={d['article']:d for d in data['devices']}
    pages = {}
    with (here/'combitech.csv').open(encoding='utf8') as rows:
        for row in csv.DictReader(rows):
            for hdz in (False,True):
                d=product(row,hdz)
                devices[d['article']]=d
                pages[d['article']] = int(row['page'])

    def add(family,page,code,name,gen,**fields):
        devices[code]=dict(article=code,series=family,family=family,category='Аксессуары',
                           name='Крышка ' + name if name in ('TS','TSS','DDS','DDT') else name,
                           deviceType=name,generator=gen,source=product_url(code),
                           verified=True,**fields)

    for code,h in [('37301',50),('37303',80),('37305',100)]:
        add('S5',64,code,'Соединительная пластина GTO','connector',height=h,thickness=0.8,length=65)
    for code,h in [('36480',50),('36500',80),('36510',100)]:
        add('S5',63,code,'Перегородка SEP','divider',height=h,length=3000,thickness=0.7)
    add('S5',88,'37501','Пластина заземления PTCE','plate')
    add('S5',105,'CM010610','Винт с крестообразным шлицем M6×10','screw',width=6,height=6,length=10)
    add('S5',105,'CM030508','Винт для электрического соединения M5×8','screw',width=5,height=5,length=8)
    add('S5',105,'CM100600','Гайка с насечкой M6','fastener')
    add('S5',53,'37378','DDS','fitting_cover',width=100,thickness=0.8,parameters=[param('width2',50),param('shape','tee_v')])
    add('S5',53,'36562','DDT','fitting_cover',width=100,thickness=0.8,parameters=[param('width2',100),param('shape','tee_h')])
    add('S5',54,'37532','TSS','fitting_cover',width=100,height=50,thickness=1,parameters=[param('shape','tee_v')])
    add('S5',55,'37252','TS','fitting_cover',width=100,height=50,thickness=1,parameters=[param('shape','tee_v')])
    add('S5',68,'37240','Цельная заглушка ТС','end_cap',width=50,height=50,thickness=1)
    add('L5',37,'CM110600','Шестигранная гайка M6','fastener')
    add('L5',37,'CM220600','Стопорная шайба M6','washer')
    for h,connector,codes in [(50,'LG5000',['LR5100','LR5200','LR5300','LR5400']),
                              (80,'LG8000',['LR8100','LR8200','LR8300','LR8400']),
                              (100,'LG1000',['LR1100','LR1200','LR1300','LR1400'])]:
        add('L5',11,connector,'Усиленный соединитель GTO L','connector',height=h,length=124,thickness=1.5)
        n=4 if h==50 else 8
        for delta,code in zip(range(100,401,100),codes):
            add('L5',13,code,'Редукционный элемент','reducer',height=h,thickness=1.2,length=126+delta,
                coating='Сендзимир',material='Сталь',parameters=[param('reduction',delta),param('profile','ladder'),
                param('connectionType','GTO LI')],description='Односторонняя редукция. Длина по развёртке.',
                compatibility=[],bom=[dict(component='DKC:'+part,quantity=count,included=False,verified=True,source=product_url(part))
                     for part,count in [(connector,1),('CM010610',n),('CM110600',n),('CM220600',n)]])
    with (here/'ladder.csv').open(encoding='utf8') as rows:
        for row in csv.DictReader(rows):
            tray=devices[row['stock']]
            page=int(row['page'])
            for i,code in enumerate(row['fittings'].split()):
                fitting=devices[code]
                assert all(tray[k]==fitting[k] for k in ('height','width','coating'))
                tray['compatibility'].append(link(code,'TRAY_CONNECTOR','L5',page,'width','height','profile','coating'))
                if i==6:
                    continue
                lid=row['covers'].split()[i]
                params=[param('shape',fitting['generator'])]
                params.extend(p for p in fitting['parameters'] if p['key']=='tail')
                add('L5',18+i,lid,'Крышка · '+fitting['deviceType'],'fitting_cover',width=tray['width'],
                    thickness=1,coating=tray['coating'],radius=fitting['radius'],parameters=params)
                fitting['compatibility'].append(link(lid,'FITTING_COVER','L5',page+1,'width','coating'))
            if tray['coating']=='Сендзимир':
                for other in devices.values():
                    if other.get('generator')=='reducer' and other['family']=='L5' and other['height']==tray['height']:
                        delta=other['parameters'][0]['value']
                        if tray['width']+delta<=600:
                            other['compatibility'].append(dict(link(tray['article'],'TRAY_CONNECTOR','L5',37,
                                'height','profile','coating','connectionType'),verified=False))
                        if tray['width']-delta>=200:
                            tray['compatibility'].append(link(other['article'],'TRAY_CONNECTOR','L5',37,'height','profile','coating'))
                if tray['height']>50:
                    tray['compatibility'].append(link('36480' if tray['height']==80 else '36500','TRAY_DIVIDER','L5',25))
    add('F5',12,'FC34182','Консоль BM для проволочного лотка','bracket',width=230,height=60,length=44,thickness=1.5)
    add('S5',68,'38500','Держатель крышки','holder',thickness=1.2)
    add('L5',11,'LG5200','Внешний соединитель GTO LI','connector',height=50,length=350,thickness=2.5)
    add('F5',11,'FC37004','Держатель крышки','holder',width=9,height=9,length=20,material='Полипропилен')
    add('F5',13,'FC37306','Соединительная пластина с центральным отверстием','connector',height=37,length=80,thickness=1.5)
    add('F5',14,'FC34247','Соединитель с семью отверстиями','connector',height=32,length=300,thickness=1.5)
    add('F5',15,'FC37310','Монтажная плата','plate',width=70,length=141,height=25,thickness=2)
    add('F5',15,'FC37304','Безвинтовое крепление для проволочного лотка','connector',height=27,length=237,thickness=1.5)
    add('F5',15,'FC37307','Безвинтовой зажим для проволочного лотка','connector')
    add('F5',16,'CM050620','Винт для монтажа проволочного лотка M6×20','screw',width=6,height=6,length=20)
    add('F5',17,'CM170600','Шайба для соединения проволочных лотков','washer',
        width=21,length=27.5,height=5.7,parameters=[param('squareHole',7)])
    add('F5',17,'CM180600','Четырёхлепестковая шайба','washer',
        width=20,length=24,height=4,parameters=[param('bore',7),param('arm',13)])
    add('F5',18,'CM000511','Комплект №1','connector',
        bom=[dict(component='DKC:'+code,quantity=1,included=True,verified=True,source=product_url(code))
             for code in ('CM050620','CM170600','CM180600','CM100600')])

    # S5 pp. 76–87 are four consecutive selection tables per side height.
    # Only use exact printed codes, including the finish suffix.
    for width,code in zip((50,80,100,150,200,300,400,500,600),'35520 35521 35522 35523 35524 35525 35526 35527 35528'.split()):
        for suffix in ('','HDZ'):
            add('S5',32,code+suffix,'Крышка прямого участка','cover',width=width,length=3000,
                height=15,thickness=0.6,coating=suffix or 'Сендзимир')
    sheet_trays=[]
    with (here/'sheet.csv').open(encoding='utf8') as rows:
        for row in csv.DictReader(rows):
            page=int(row['page'])
            items=[devices[c] for c in row['codes'].split() if c in devices]
            if page in (76,80,84):
                stock=[d for d in items if d.get('generator')=='straight' and d['height']==int(row['height'])]
                sheet_trays.extend(stock)
            for tray in stock:
                for item in items:
                    if (item.get('width')!=tray['width'] or item.get('coating')!=tray['coating']
                            or item.get('generator')=='straight'):
                        continue
                    if item['generator']=='cover':
                        tray['compatibility'].append(link(item['article'],'TRAY_COVER','S5',page,'width','coating'))
                    elif item.get('height')==tray['height'] and item.get('category')=='Фасонные элементы':
                        tray['compatibility'].append(link(item['article'],'TRAY_CONNECTOR','S5',page,
                            'width','height','profile','coating','connectionType'))

    # A reducer or unequal tee has two nominal widths. These are calculated
    # candidates. Lua still checks the dimensions of the selected physical port.
    for item in devices.values():
        if item.get('deviceType') not in ('RRC','TDSA','TDSR','Телескопический расширитель'):
            continue
        if item['generator']=='extension' and item['coating']!='Сендзимир':
            continue
        page=pages[item['article']]
        outlet=next((p['value'] for p in item['parameters'] if p['key']=='width2'),item['width'])
        for tray in sheet_trays:
            if tray['height']!=item['height'] or tray['coating']!=item['coating']:
                continue
            fields=('height','profile','coating','material','connectionType')
            if tray['width']==item['width']:
                tray['compatibility'].append(dict(link(item['article'],'TRAY_CONNECTOR','S5',page,'width',*fields),
                                                  verified=False))
            if outlet!=item['width'] and tray['width']==outlet:
                item['compatibility'].append(dict(link(tray['article'],'TRAY_CONNECTOR','S5',page,*fields),
                                                  verified=False))
    # Pair only the catalogued shapes and finishes. The B600 entry for
    # the two CPO covers is absent from the packing list on p. 88.
    for page,shape,radius,tail,codes in [
        (33,'elbow_h90',100,30,'38000 38001 38002 38003 38004 38005 38006 38007 38008'),
        (34,'elbow_h45',150,0,'38020 38021 38022 38023 38024 38025 38026 38027 38028'),
        (46,'tee_h',100,30,'38040 38041 38042 38043 38044 38045 38046 38047 38048')]:
        for w,code in zip((50,80,100,150,200,300,400,500,600),codes.split()):
            bom=kit(94,CM030508=6,**{'37501':3}) if page==46 else (
                kit(88,CM030508=4,**{'37501':2}) if w<600 else [])
            add('S5',page,code,'Крышка · '+sheet[page][0],'fitting_cover',width=w,radius=radius,thickness=0.8,
                coating='Сендзимир',parameters=[param('shape',shape),param('tail',tail)],bom=bom)
            for fitting in devices.values():
                if (fitting['family']=='S5' and fitting.get('generator')==shape and fitting.get('width')==w
                        and fitting.get('coating')=='Сендзимир'):
                    fitting['compatibility'].append(link(code,'FITTING_COVER','S5',page,'width','coating'))
    for d in devices.values():
        if d.get('generator')=='straight' and d['family'] in ('L5','F5') and d.get('coating')!='HDZ':
            width=d['width']
            for cover in ('35520','35522','35523','35524','35525','35526','35527','35528'):
                if devices[cover]['width']==width:
                    d['compatibility'].append(link(cover,'TRAY_COVER',d['family'],10,'width'))
    # F5 p. 14 permits transitions from sheet or ladder to wire. Select
    # candidates by the listed section and execution, then validate each port.
    with (here/'wire.csv').open(encoding='utf8') as rows:
        for row in csv.DictReader(rows):
            w,h,adapter=int(row['width']),int(row['height']),row['adapter']
            add('F5',14,adapter,'Переходник с проволочного на листовой лоток','transition',width=w,height=h,
                length=100,thickness=1,material='Сталь',coating='Тип 1',compatibility=[],
                parameters=[param('profile','wire'),param('connectionType','CM000511'),
                            param('inletProfiles','sheet ladder'),param('sideLength',66)])
            for tray in devices.values():
                if (tray.get('generator')!='straight' or tray['coating']=='HDZ'
                        or (tray['width'],tray['height'])!=(w,h)):
                    continue
                if tray['family']=='F5':
                    tray['forming']=[dict(form='branch',component='DKC:CM000511',quantity=int(row['branchKits']),
                                          verified=True,source=product_url('CM000511'))]
                    parent,target=devices[adapter],tray['article']
                else:
                    parent,target=tray,adapter
                parent['compatibility'].append(dict(link(target,'TRAY_CONNECTOR','F5',14,'width','height','material'),
                                                     verified=False))
    for d in devices.values():
        if not d.get('name'):
            d['name'] = f"Изделие {d['family']} · {d['article']}"
            d['description'] = 'Наименование и характеристики не проверены.'
        else:
            dimensions = [f'{label} {d[key]} мм' for key, label in
                          [('width','ширина'), ('height','высота'), ('length','длина'), ('thickness','толщина')]
                          if d.get(key) and (key not in ('width', 'height') or '×' not in d['name'])]
            d.setdefault('description', f"{d['name']} серии {d['family']}" +
                         (', ' + ', '.join(dimensions) if dimensions else '') + '.')
    data.update(version='13.2',devices=list(devices.values()))
    return data
