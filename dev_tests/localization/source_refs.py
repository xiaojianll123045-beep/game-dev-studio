"""Source-side requirements for the built-in C# catalogs (independent of their keys)."""
import re

KEY = r'"([\w.-]+)"'
CALL = r'\bLoc\s*\.\s*TrF?\s*\(\s*'
DELIMITER = re.compile(r'[()\[\]{},]')
CATEGORY = re.compile(r'\s*' + KEY + r'\s*[,)]')
FIRST_LITERAL = re.compile(CALL + KEY + r'\s*(?=[,)])')
QUICK_SCAN = re.compile(r'\bLoc\.TrF?\(\s*' + KEY + r'(\s*[,)]|)')
# Keep line positions and key literals. Hide comments and display strings, but visit
# the executable holes in $"...{Loc.Tr("key")}...", including nested interpolation.
TOKEN = re.compile(r'''//[^\n]*|/\*[\s\S]*?\*/|\$*"{3,}|(?:\$@|@\$|\$)"|@"(?:""|[^"])*"|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*'|[{}]''')
INTERPOLATED = re.compile(r'\\.|\{\{|\}\}|[{"]')
VERBATIM = re.compile(r'""|\{\{|\}\}|[{"]')


def code_view(text):
    pieces = []

    def mask(start, end, marker=' '):
        pieces.append(re.sub(r'[^\n]', marker, text[start:end]))

    def code(pos, hole=False):
        depth = 0
        while match := TOKEN.search(text, pos):
            pieces.append(text[pos:match.start()])
            token, pos = match[0], match.end()
            if token in ('{', '}'):
                pieces.append(token)
                if token == '}' and hole and depth == 0:
                    return pos
                depth += 1 if token == '{' else -1
            elif token.startswith('/'):
                mask(match.start(), pos)
            elif token.lstrip('$').startswith('"""'):
                end = text.find(token.lstrip('$'), pos)
                pos = len(text) if end < 0 else end + len(token.lstrip('$'))
                mask(match.start(), pos, '~')
            elif token in ('$"', '@$"', '$@"'):
                mask(match.start(), pos, '~')
                body = VERBATIM if '@' in token else INTERPOLATED
                while part := body.search(text, pos):
                    mask(pos, part.end(), '~')
                    pos = part.end()
                    if part[0] == '"':
                        break
                    if part[0] == '{':
                        pos = code(pos, True)
            elif re.fullmatch(KEY, token.lstrip('@')):
                pieces.append(token.replace('@', ' ', 1) if token.startswith('@') else token)
            else:
                mask(match.start(), pos, '~')
        pieces.append(text[pos:])
        return len(text)

    code(0)
    return ''.join(pieces)


# Values are enum members, not the keys already present in either language.
ENUM_KEYS = {
    'GameGenre': ('genre.{}',), 'GameTheme': ('theme.{}',), 'Platform': ('plat.{}',),
    'DevPhase': ('phase.{}',), 'EngineBizModel': ('eng.{}',), 'MarketingStrategy': ('mkt.{}',),
    'BonusRoom': ('room.{}', 'room.{}_desc'), 'HouseTier': ('house.{}',),
    'ComponentCategory': ('compcat.{}',), 'SkillType': ('skill.{}', *(f'workui.contract.{{}}.{i}' for i in range(3))),
    'HeirType': ('legacy.heir_{}', 'legacy.heir_{}_desc'), 'OrgStage': ('sim.structure.{}',),
    'EconomyPhase': ('sim.phase.{}', 'desk.cycle_{lower}'), 'PlaytestFocus': ('review.{lower}',),
    'DesignPhilosophy': ('design.philosophy.{lower}.name', 'design.philosophy.{lower}.desc'),
}
# Source registries with one ID per match. Optional mod-provided IDs and help
# arguments guarded by HasKey are deliberately outside the built-in contract.
ID_CALLS = {
    'ModConsole.cs': (r'\bRegisterBuiltin\(\s*', ('modui.command.{}',)),
    'ModSandbox.cs': (r'\bModConsole\.RegisterBuiltin\(\s*', ('modui.command.{}',)),
    'CardSystem.cs': (r'\b(?:Free|Paid)\(\s*', ('card.{}', 'card.{}_desc')),
    'TechTreeData.cs': (r'\bnew\s+TechInfo\(\s*', ('tech.{}', 'tech.effect.{}', 'tech.tag.{}')),
    'CompetitionDesk.cs': (r'\(ActionType\.\w+\s*,\s*', ('corp.{}',)),
    'StoryEvents.cs': (r'\bChoice\(\s*', ('evt.streamer_meme.opt{}',)),
}
ARRAYS = {
    'TutorialManager.cs': {'ChapterKeys': ('tut.{}.title', 'tut.{}.body')},
    'StudioArcade.cs': {'BuiltInIds': ('arcade.{}', 'arcade.{}.help')},
    'UISystemEx.cs': {'categories': ('workui.wiki.tab_{}', 'encyclopedia.{}')},
    'IPSystemEx.cs': {'mediaTypes': ('sim.media.{}',)},
    'AchievementCard.cs': {'QuoteKeys': ('{}',)},
    'GameDevPopup.cs': {'DesignKeys': ('design.{}.name',)},
    'DevMenu.cs': {'DesignKeys': ('design.{}.name',)},
}


def cashbook_refs(source):
    # The second argument is the category. Amount expressions may contain nested
    # calls with commas. Other arguments include amounts and player-supplied text.
    for call in re.finditer(r'\b(?:EarnMoney|SpendMoney|SetCashDuringPlay)\s*\(', source):
        depth = 0
        for token in DELIMITER.finditer(source, call.end()):
            char = token[0]
            if depth == 0 and char in ',)':
                if char == ',':
                    category = CATEGORY.match(source, token.end())
                    if category:
                        yield 'cashbook.tx.' + category[1], category.start(1)
                break
            depth += 1 if char in '([{' else -1 if char in ')]}' else 0


def family_refs(name, source, text):
    """Yield (key, source offset) for finite runtime families and key-bearing APIs."""
    def expand(ident, offset, templates):
        for template in templates:
            yield template.format(ident, lower=ident.lower()), offset

    if name != 'ModTestRunner.cs':  # synthetic positive/negative balance tests
        yield from cashbook_refs(source)
    for enum in re.finditer(r'\benum\s+(\w+)\s*(?::\s*\w+\s*)?\{([^}]*)\}', source):
        for item in re.finditer(r'(?:^|,)\s*(\w+)', enum[2]):
            yield from expand(item[1], enum.start(2) + item.start(1), ENUM_KEYS.get(enum[1], ()))
    if name in ID_CALLS:
        pattern, templates = ID_CALLS[name]
        for match in re.finditer(pattern + KEY + r'\s*[,)]', source):
            yield from expand(match[1], match.start(1), templates)
    for var, templates in ARRAYS.get(name, {}).items():
        pattern = rf'\b{var}\s*=\s*(?:new\s*\[\s*\]\s*)?\{{([^}}]*)\}}'
        for array in re.finditer(pattern, source):
            for item in re.finditer(KEY, array[1]):
                yield from expand(item[1], array.start(1) + item.start(), templates)
    if name == 'StudioDesk.cs':
        dock = re.search(r'\bentries\s*=\s*\{([^}]+)\}', source)
        if dock:
            # The MoreTab entry uses a bilingual caption instead of a hud/desk key.
            for item in re.finditer(r'\(\d+\s*,\s*' + KEY, dock[1]):
                yield from expand(item[1], dock.start(1) + item.start(), ('hud.{}', 'desk.nav_{}'))
    if name == 'VictoryManager.cs':
        endings = re.search(r'\bEndings\s*=\s*\{([^}]+)\}', source)
        if endings:
            constants = dict(re.findall(r'\b(\w+)\s*=\s*' + KEY, source[:endings.start()]))
            for entry in re.finditer(r'\bnew\s*\(\s*(?:' + KEY + r'|(\w+))\s*[,)]', endings[1]):
                ident = entry[1] or constants.get(entry[2])
                if ident is None:
                    raise ValueError(f'{name}: cannot resolve built-in ending {entry[2]}')
                yield from expand(ident, endings.start(1) + entry.start(), ('ending.{}.title', 'ending.{}.desc', 'ending.{}.scene'))
    # Both the label and its formatted counterpart pass their first argument to Loc.
    for call in re.finditer(r'\b(?:LUI\.Tr(?:F?Label|Button)|DeskText)\s*\(\s*' + KEY + r'\s*[,)]', source):
        yield ('desk.' if call[0].startswith('DeskText') else '') + call[1], call.start()
    # Simple conditional keys are also common in buttons and tooltips.
    for branch in re.finditer(CALL + r'[\w.! ]+\s*\?\s*' + KEY + r'\s*:\s*' + KEY + r'\s*[,)]', source):
        yield branch[1], branch.start(1)
        yield branch[2], branch.start(2)
    if name in ('CrisisEventTree.cs', 'LiveOpsSystem.cs'):
        for field in re.finditer(r'\b(?:Title|Desc|Label|Result|ResultDesc)Key\s*=\s*' + KEY, source):
            yield field[1], field.start()
    if name == 'StudioCashbook.cs':
        filters = re.search(r'foreach\s*\(string\s+key\s+in\s+new\[\]\s*\{([^}]+)\}\)\s*filter\.AddItem', source)
        if filters:
            for item in re.finditer(KEY, filters[1]):
                yield 'cashbook.filter.' + item[1], filters.start(1) + item.start()
    if name in ('GameDevManager.cs', 'CommunitySystemEx.cs'):
        for outlets in re.finditer(r'Enumerable\.Range\((\d+),\s*(\d+)\)\.Select\(index\s*=>\s*Loc\.Tr\(', source):
            if not text[outlets.end():].lstrip().startswith('$"review.outlet_{index}"'):
                continue
            start, count = map(int, outlets.groups())
            for index in range(start, start + count):
                yield f'review.outlet_{index}', outlets.start()


def audit_sources(audit, catalogs, main):
    loose, complete = set(), set()
    refs, families = {}, {}
    playtest_calls, playtest_entries = {}, set()
    for path in sorted((audit.root / 'scripts').rglob('*.cs')):
        text = path.read_text('utf-8-sig')
        for match in QUICK_SCAN.finditer(text):
            loose.add(match[1])
            if match[2]:
                complete.add(match[1])
        source = code_view(text)
        relative = path.relative_to(audit.root).as_posix()

        def record(bucket, key, offset):
            if key not in bucket:
                bucket[key] = f'{relative}:{1 + text.count(chr(10), 0, offset)}'

        for call in FIRST_LITERAL.finditer(source):
            record(refs, call[1], call.start())
        for key, offset in family_refs(path.name, source, text):
            record(families, key, offset)
        # PlaytestText.Get installs bilingual C# tuples on first use (outside Loc.Init).
        for call in re.finditer(r'\bPlaytestText\.Get\(\s*' + KEY + r'\s*[,)]', source):
            record(playtest_calls, call[1], call.start())
        if path.name == 'PlaytestText.cs':
            entries = re.search(r'\bEntries\s*=\s*\{(.*?)\}\s*;', source, re.S)
            if entries:
                playtest_entries.update(re.findall(r'\(\s*' + KEY + r'\s*,', entries[1]))

    for label, keys in [('first quoted segment', loose), ('complete quoted argument', complete)]:
        absent = ' '.join(f'{lang}={len(keys - main[lang].keys())}' for lang in main)
        audit.sizes.append(f'quick scan ({label}, includes comments): {len(keys)}; outside main {absent}')
    audit.sizes.append('concatenated prefixes: ' + ', '.join(sorted(loose - complete)))
    audit.sizes.append(f'source: {len(refs)} direct literal keys; {len(families)} keys from families/wrappers; '
                       f'{len(playtest_calls)} literal PlaytestText keys')
    for key, location in sorted((families | refs).items()):
        missing = [lang for lang, catalog in catalogs.items() if key not in catalog]
        if missing:
            audit.errors.append(f'{location}: {key}: source reference missing {", ".join(missing)}')
    for key in sorted(playtest_calls.keys() - playtest_entries):
        audit.errors.append(f'{playtest_calls[key]}: playtest.{key}: missing from PlaytestText.Entries')
