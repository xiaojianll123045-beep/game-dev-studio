from pathlib import Path
import json
from mesh import OUT
from wardrobe import PEOPLE, skin
from employee_rig import employee
from exhibition import BUILDINGS, building

if __name__ == '__main__':
    OUT.mkdir(exist_ok=True)
    employee().save('EmployeeOriginal')
    entries = []
    for prefix, table, make in [('P', PEOPLE, skin), ('B', BUILDINGS, building)]:
        for n, row in enumerate(table, 1):
            code = f'{prefix}{n:02}'
            make(n).save(code)
            entries.append(dict(id=code, zh=row[0], en=row[1]))
    (OUT.parent/'catalog.json').write_text(json.dumps(entries, ensure_ascii=False, indent=2),encoding='utf-8')

