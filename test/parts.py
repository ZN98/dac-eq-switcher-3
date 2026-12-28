"""Checks that each part of src only uses the parts before it in this list, so that they don't come to depend on each other in circles."""
import re
from pathlib import Path

ORDER = ['Common', 'Eq', 'Dac', 'Audio', 'Apo', 'Rules', 'Actions', 'Hotkeys', 'Settings', 'Playback', 'Automation', 'Services', 'Presentation', 'App']
NOT_CODE = re.compile(r'//[^\n]*|/\*.*?\*/|@"(?:[^"]|"")*"|"(?:\\.|[^"\\\n])*"', re.S)

METHOD = re.compile(r'(?<!new )\b[A-Z]\w*(?=\()')   # called or defined, which can have the name of a type


def wrong(src):
    code, home = {}, {}
    for file in src.glob('*/*.cs'):
        text = NOT_CODE.sub('""', file.read_text(encoding='utf-8-sig'))
        code[file] = text
        for name in re.findall(r'^    (?:[a-z]+ )*(?:class|struct|interface|enum) (\w+)', text, re.M):
            home[name] = file.parent.name
    found = [f'{part} is not in the list of test/parts.py' for part in {f.parent.name for f in code} - set(ORDER)]
    for file, text in code.items():
        part = file.parent.name
        # a name after a dot is a member; one before a brace, an arrow or an assignment is a property with the name of a type
        for name in set(re.findall(r'(?<![\w.])([A-Z]\w*)\b(?!\s*(?:=|\{|;|,|\)))', METHOD.sub('', text))):
            if name in home and part in ORDER and home[name] in ORDER and ORDER.index(home[name]) > ORDER.index(part):
                found.append(f'{file.relative_to(src)} uses {name}, which belongs to {home[name]}')
    return sorted(found)


if __name__ == '__main__':
    problems = wrong(Path(__file__).parent.parent / 'src')
    print('\n'.join(problems) or 'The parts are separate')
    raise SystemExit(bool(problems))
