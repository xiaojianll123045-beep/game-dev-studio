"""Build the 48 one-tile props for Launch Night. Coordinates are in office metres."""

from mesh import Model, INK, CREAM, GOLD, TEAL, RED, WOOD, STEEL, NAVY

GROUPS = [
    (
        "archive",
        [
            ("首版游戏盒", "First Edition Box"),
            ("软盘收纳架", "Floppy Disk Rack"),
            ("卡带陈列槽", "Cartridge Tray"),
            ("典藏铁盒", "Steelbook Stand"),
            ("开发者手册", "Developer Manual"),
            ("像素海报", "Pixel Art Poster"),
            ("金唱片", "Gold Record"),
            ("原声磁带", "Soundtrack Cassette"),
            ("分镜画板", "Storyboard Easel"),
            ("手稿夹", "Sketch Clipboard"),
            ("奖杯", "Launch Trophy"),
            ("纪念徽章框", "Enamel Pin Frame"),
        ],
    ),
    (
        "workbench",
        [
            ("袖珍显像管", "Mini CRT"),
            ("掌机底座", "Handheld Dock"),
            ("透明机箱", "Windowed PC"),
            ("示波器", "Oscilloscope"),
            ("摇杆控制台", "Arcade Stick"),
            ("工程键盘", "Workshop Keyboard"),
            ("立体声耳机", "Studio Headphones"),
            ("场记板", "Clapperboard"),
            ("盒式摄影机", "Box Camera"),
            ("焊台", "Soldering Station"),
            ("机架音箱", "Monitor Cabinet"),
            ("台式麦克风", "Desk Microphone"),
        ],
    ),
    (
        "premiere",
        [
            ("检票台", "Ticket Desk"),
            ("片场聚光灯", "Studio Spotlight"),
            ("天鹅绒围栏", "Velvet Rope"),
            ("首映立牌", "Premiere Marquee"),
            ("爆米花车", "Popcorn Cart"),
            ("彩旗门架", "Pennant Arch"),
            ("纪念票卷", "Ticket Rolls"),
            ("三色信号灯", "Cue Lights"),
            ("纸花礼炮", "Confetti Cannon"),
            ("签名留言板", "Autograph Board"),
            ("摄影反光板", "Photo Reflector"),
            ("庆功蛋糕", "Wrap Party Cake"),
        ],
    ),
    (
        "lounge",
        [
            ("多肉花盆", "Succulent Pot"),
            ("蕨类花架", "Fern Stand"),
            ("圆球阅读灯", "Globe Lamp"),
            ("折叠露营椅", "Camping Chair"),
            ("唱片手提箱", "Record Suitcase"),
            ("小咖啡磨", "Coffee Grinder"),
            ("手冲咖啡架", "Pour-over Stand"),
            ("保温杯架", "Flask Rack"),
            ("棋盘桌", "Chess Table"),
            ("乐谱架", "Music Stand"),
            ("鼓槌与小鼓", "Snare and Sticks"),
            ("屋顶风向标", "Rooftop Weather Vane"),
        ],
    ),
]


def prop(index):
    m = Model()
    b, r, o = m.box, m.round, m.oval

    def plinth(w=0.52, d=0.38):
        b(0, 0.034, 0, w, 0.068, d, WOOD)

    def stand(h):
        plinth()
        r(0, h / 2, 0, 0.055, h, 0.055, STEEL)

    def frame(w, h, c, y=None):
        y = h / 2 + 0.065 if y is None else y
        b(0, y, 0, w, h, 0.064, WOOD)
        b(0, y, 0.04, w - 0.035, h - 0.035, 0.024, c)

    def panel(x, y, z, w, h, c):
        b(x, y, z, w, h, 0.024, c)

    def disc(x, y, z, w, c):
        r(x, y, z, w, 0.032, w, c, angle=(90, 0, 0))

    def screen(w, h):
        plinth()
        b(0, 0.27, -0.02, w, h, 0.27, NAVY)
        panel(0, 0.29, 0.125, w * 0.80, h * 0.65, "9ed9c2")

    def table(w, d, h):
        for x in [-1, 1]:
            for z in [-1, 1]:
                b(x * w * 0.39, h * 0.5, z * d * 0.38, 0.035, h, 0.035, STEEL)
        b(0, h, 0, w, 0.045, d, WOOD)

    def handles(y, z):
        for x in (-0.10, 0.10):
            b(x, y, z, 0.025, 0.075, 0.03, STEEL)
        b(0, y + 0.034, z, 0.22, 0.025, 0.03, STEEL)

    if index == 1:
        plinth()
        frame(0.33, 0.42, NAVY)
        disc(0, 0.34, 0.073, 0.145, GOLD)
        panel(0, 0.16, 0.074, 0.20, 0.035, TEAL)
    elif index in (2, 3):
        plinth()
        b(0, 0.095, 0, 0.46, 0.105, 0.29, NAVY)
        for i, c in enumerate([TEAL, RED, GOLD]):
            z = -0.10 + i * 0.11
            b(0, 0.21 + i * 0.023, z, 0.30, 0.22, 0.034, c)
            panel(0, 0.19 + i * 0.023, z + 0.02, 0.19, 0.08, CREAM)
            if index == 2:
                panel(0.055, 0.28 + i * 0.023, z + 0.022, 0.12, 0.06, STEEL)
            else:
                b(0.145, 0.24, z, 0.03, 0.16, 0.038, INK)
    elif index in (4, 5):
        plinth()
        b(0, 0.245, 0, 0.32, 0.39, 0.09, STEEL if index == 4 else CREAM, (-9, 0, 0))
        panel(-0.12, 0.24, 0.077, 0.032, 0.34, RED)
        if index == 4:
            disc(0.025, 0.30, 0.082, 0.15, TEAL)
        else:
            for i in range(4):
                panel(0.016, 0.19 + i * 0.035, 0.077, 0.16 - i * 0.012, 0.015, INK)
    elif index in (6, 9, 10, 12, 34, 35):
        plinth()
        frame(
            0.46,
            0.39,
            {6: NAVY, 9: CREAM, 10: "d4aa75", 12: "496f68", 34: CREAM, 35: "d1e1df"}[
                index
            ],
        )
        if index == 6:
            for i in range(4):
                b(
                    -0.16 + i * 0.099,
                    0.15 + i * 0.043,
                    0.062,
                    0.098,
                    0.10,
                    0.019,
                    [TEAL, STEEL, GOLD, RED][i],
                )
                disc(0.11, 0.36, 0.063, 0.07, GOLD)
        elif index == 9:
            for i in range(4):
                panel(
                    (i % 2 - 0.5) * 0.20,
                    0.18 + (i // 2) * 0.16,
                    0.063,
                    0.16,
                    0.11,
                    [STEEL, TEAL, RED, GOLD][i],
                )
        elif index == 10:
            panel(0, 0.25, 0.06, 0.32, 0.26, CREAM)
            panel(0, 0.405, 0.081, 0.16, 0.045, STEEL)
        elif index == 12:
            for i in range(6):
                disc(
                    (i % 3 - 1) * 0.125,
                    0.19 + (i // 3) * 0.15,
                    0.075,
                    0.065,
                    [GOLD, RED, TEAL][i % 3],
                )
        elif index == 34:
            for i in range(7):
                b(
                    (i % 3 - 1) * 0.11,
                    0.17 + 0.043 * i,
                    0.067,
                    0.082,
                    0.014,
                    0.014,
                    [NAVY, RED, TEAL][i % 3],
                    (0, 0, (-1) ** i * 18),
                )
        else:
            disc(0, 0.26, 0.068, 0.32, "f6e6bd")
            b(0, 0.51, 0, 0.065, 0.08, 0.065, INK)
    elif index == 7:
        plinth()
        frame(0.44, 0.43, NAVY)
        disc(0, 0.30, 0.07, 0.30, GOLD)
        disc(0, 0.30, 0.10, 0.07, RED)
        panel(0, 0.12, 0.066, 0.19, 0.03, CREAM)
    elif index == 8:
        plinth()
        frame(0.46, 0.27, TEAL)
        panel(0, 0.23, 0.065, 0.36, 0.13, CREAM)
        disc(-0.10, 0.23, 0.09, 0.072, INK)
        disc(0.10, 0.23, 0.09, 0.072, INK)
    elif index == 11:
        plinth()
        r(0, 0.13, 0, 0.14, 0.16, 0.14, GOLD)
        r(0, 0.32, 0, 0.32, 0.26, 0.32, GOLD, [(-0.5, 0.36), (0.35, 1), (0.5, 0.96)])
        r(0, 0.461, 0, 0.22, 0.016, 0.22, "926739")
    elif index in (13, 16):
        screen(0.46, 0.33)
        for i in range(6):
            panel(
                -0.143 + i * 0.057,
                0.30 + (0.035 * (-1) ** i if index == 16 else -0.06 + i * 0.018),
                0.144,
                0.047,
                0.026,
                TEAL,
            )
        if index == 16:
            disc(0.16, 0.16, 0.15, 0.044, RED)
            disc(0.09, 0.16, 0.15, 0.044, GOLD)
        else:
            b(0, 0.09, 0.045, 0.38, 0.075, 0.30, CREAM)
    elif index == 14:
        plinth()
        b(0, 0.115, 0, 0.43, 0.13, 0.21, NAVY)
        b(0, 0.26, 0, 0.33, 0.27, 0.055, TEAL)
        panel(0, 0.285, 0.04, 0.19, 0.14, INK)
        disc(0.123, 0.23, 0.046, 0.038, GOLD)
    elif index == 15:
        plinth()
        b(0, 0.30, 0, 0.27, 0.51, 0.32, INK)
        panel(0, 0.30, 0.17, 0.22, 0.42, "53828c")
        disc(0, 0.35, 0.19, 0.15, STEEL)
        disc(0, 0.17, 0.19, 0.09, TEAL)
    elif index in (17, 18):
        b(0, 0.085, 0, 0.53, 0.16, 0.30, NAVY)
        if index == 17:
            r(-0.14, 0.21, 0, 0.028, 0.17, 0.028, STEEL)
            o(-0.14, 0.30, 0, 0.082, 0.082, 0.082, RED)
            for i in range(4):
                r(
                    0.04 + i % 2 * 0.09,
                    0.18,
                    (i // 2 - 0.5) * 0.09,
                    0.064,
                    0.03,
                    0.064,
                    [GOLD, TEAL][i % 2],
                )
        else:
            for i in range(21):
                b(
                    (i % 7 - 3) * 0.064,
                    0.178,
                    (i // 7 - 1) * 0.075,
                    0.051,
                    0.031,
                    0.059,
                    CREAM if i < 19 else RED,
                )
    elif index == 19:
        stand(0.38)
        b(0, 0.44, 0, 0.29, 0.044, 0.07, INK)
        [b(s * 0.15, 0.32, 0, 0.038, 0.22, 0.07, STEEL) for s in [-1, 1]]
        [o(s * 0.142, 0.205, 0, 0.089, 0.14, 0.12, TEAL) for s in [-1, 1]]
    elif index == 20:
        return clapper()
    elif index == 21:
        stand(0.26)
        b(0, 0.35, 0, 0.31, 0.19, 0.18, NAVY)
        disc(0.04, 0.35, 0.11, 0.13, STEEL)
        disc(0.04, 0.35, 0.14, 0.082, INK)
        handles(0.48, 0)
    elif index == 22:
        plinth()
        b(-0.12, 0.12, 0, 0.19, 0.17, 0.21, NAVY)
        panel(-0.12, 0.14, 0.115, 0.12, 0.065, TEAL)
        r(0.12, 0.13, 0, 0.13, 0.16, 0.13, STEEL)
        b(0.13, 0.25, 0, 0.045, 0.24, 0.045, RED, (0, 0, -16))
        b(0.17, 0.40, 0, 0.019, 0.095, 0.02, STEEL, (0, 0, -16))
    elif index == 23:
        plinth(0.38, 0.32)
        b(0, 0.30, 0, 0.29, 0.48, 0.23, WOOD)
        disc(0, 0.25, 0.13, 0.21, INK)
        disc(0, 0.43, 0.13, 0.08, STEEL)
    elif index == 24:
        stand(0.27)
        o(0, 0.39, 0, 0.14, 0.26, 0.14, STEEL)
        [panel(0, 0.34 + i * 0.032, 0.074, 0.094, 0.012, INK) for i in range(4)]
    elif index == 25:
        table(0.50, 0.34, 0.32)
        b(0, 0.19, 0.13, 0.43, 0.22, 0.032, TEAL)
        b(0.08, 0.38, 0, 0.13, 0.08, 0.15, CREAM)
        b(-0.15, 0.52, 0, 0.023, 0.36, 0.023, STEEL)
        panel(-0.15, 0.65, 0, 0.16, 0.09, RED)
    elif index == 26:
        stand(0.36)
        b(0, 0.43, 0, 0.24, 0.21, 0.25, INK)
        disc(0, 0.43, 0.145, 0.20, GOLD)
        b(0.13, 0.37, 0, 0.026, 0.16, 0.045, STEEL)
    elif index == 27:
        for x in [-0.23, 0.23]:
            r(x, 0.033, 0, 0.16, 0.066, 0.16, INK)
            r(x, 0.24, 0, 0.034, 0.42, 0.034, GOLD)
            o(x, 0.46, 0, 0.085, 0.085, 0.085, GOLD)
        for i in range(5):
            b(
                (i - 2) * 0.09,
                0.36 + abs(i - 2) ** 2 * 0.017,
                0,
                0.103,
                0.035,
                0.035,
                RED,
                (0, 0, (i - 2) * 16),
            )
    elif index == 28:
        plinth()
        frame(0.32, 0.52, RED)
        panel(0, 0.32, 0.063, 0.22, 0.36, CREAM)
        [
            disc(s * 0.12, 0.15 + i * 0.10, 0.066, 0.025, GOLD)
            for s in [-1, 1]
            for i in range(4)
        ]
    elif index == 29:
        table(0.43, 0.29, 0.27)
        b(0, 0.39, 0, 0.36, 0.21, 0.24, "glass")
        b(0, 0.51, 0, 0.44, 0.055, 0.31, RED)
        [
            o(-0.12 + i % 4 * 0.08, 0.32 + i // 4 * 0.043, 0, 0.08, 0.07, 0.095, GOLD)
            for i in range(8)
        ]
        [disc(s * 0.15, 0.09, 0.13, 0.15, INK) for s in [-1, 1]]
    elif index == 30:
        for x in [-0.27, 0.27]:
            r(x, 0.025, 0, 0.15, 0.05, 0.15, INK)
            b(x, 0.29, 0, 0.03, 0.54, 0.03, WOOD)
        b(0, 0.54, 0, 0.57, 0.022, 0.022, CREAM)
        for i in range(5):
            r(
                (i - 2) * 0.10,
                0.48,
                0,
                0.09,
                0.13,
                0.038,
                [RED, GOLD, TEAL][i % 3],
                [(-0.5, 0.07), (0.5, 1)],
                4,
            )
    elif index == 31:
        plinth()
        for i, c in enumerate([RED, TEAL, GOLD]):
            disc((i - 1) * 0.13, 0.18 + i * 0.038, 0, 0.16, c)
            disc((i - 1) * 0.13, 0.18 + i * 0.038, 0.03, 0.05, INK)
            b((i - 1) * 0.13 + 0.047, 0.134, 0.05, 0.065, 0.11, 0.016, c, (0, 0, 19))
    elif index == 32:
        stand(0.25)
        b(0, 0.38, 0, 0.40, 0.15, 0.10, INK)
        [
            disc((i - 1) * 0.116, 0.38, 0.063, 0.084, c)
            for i, c in enumerate([RED, GOLD, TEAL])
        ]
    elif index == 33:
        plinth()
        r(0, 0.27, 0, 0.16, 0.43, 0.16, RED, angle=(-27, 0, 0))
        r(0, 0.44, -0.09, 0.19, 0.045, 0.19, GOLD, angle=(-27, 0, 0))
        [disc(s * 0.12, 0.11, 0.06, 0.12, INK) for s in [-1, 1]]
    elif index == 36:
        r(0, 0.035, 0, 0.46, 0.07, 0.46, STEEL)
        r(0, 0.16, 0, 0.37, 0.20, 0.37, "edba9f")
        r(0, 0.30, 0, 0.25, 0.12, 0.25, CREAM)
        [
            b((i - 1) * 0.052, 0.40, 0, 0.023, 0.12, 0.024, [RED, TEAL, GOLD][i])
            for i in range(3)
        ]
    elif index in (37, 38):
        h = 0.12 if index == 37 else 0.28
        if index == 38:
            table(0.32, 0.30, h)
        r(0, h + 0.03, 0, 0.24, 0.20, 0.24, "ad684f", [(-0.5, 0.72), (0.5, 1)])
        for i in range(7):
            import math

            a = i * math.tau / 7
            o(
                0.085 * math.sin(a),
                h + 0.17,
                0.085 * math.cos(a),
                0.08,
                0.16 if index == 37 else 0.27,
                0.07,
                ["468267", "699c67"][i % 2],
                (28, i * 360 / 7, 0),
            )
    elif index == 39:
        stand(0.32)
        o(0, 0.44, 0, 0.27, 0.25, 0.27, CREAM)
        r(0, 0.31, 0, 0.14, 0.035, 0.14, GOLD)
    elif index == 40:
        table(0.34, 0.32, 0.21)
        b(0, 0.36, -0.14, 0.34, 0.28, 0.045, TEAL, (-10, 0, 0))
        [b(s * 0.19, 0.28, 0, 0.033, 0.04, 0.28, WOOD) for s in [-1, 1]]
    elif index == 41:
        plinth()
        b(0, 0.13, 0, 0.43, 0.14, 0.29, TEAL)
        b(0, 0.31, -0.13, 0.43, 0.24, 0.032, TEAL)
        r(-0.045, 0.212, 0, 0.22, 0.014, 0.22, INK)
        b(0.13, 0.23, 0, 0.022, 0.026, 0.19, STEEL, (0, 15, 0))
    elif index == 42:
        plinth()
        b(0, 0.17, 0, 0.23, 0.21, 0.21, WOOD)
        r(0, 0.33, 0, 0.21, 0.12, 0.21, STEEL)
        b(0.07, 0.41, 0, 0.17, 0.023, 0.02, INK)
        o(0.15, 0.45, 0, 0.045, 0.08, 0.045, WOOD)
    elif index == 43:
        plinth()
        b(-0.12, 0.28, 0, 0.027, 0.50, 0.027, STEEL)
        b(-0.03, 0.47, 0, 0.23, 0.025, 0.035, STEEL)
        r(0.055, 0.40, 0, 0.16, 0.14, 0.16, CREAM, [(-0.5, 0.23), (0.5, 1)])
        r(0.055, 0.18, 0, 0.14, 0.19, 0.14, TEAL)
    elif index == 44:
        plinth()
        [
            r((i - 1) * 0.13, 0.20, 0, 0.10, 0.32 - i * 0.035, 0.10, c)
            for i, c in enumerate([TEAL, RED, NAVY])
        ]
        [
            r((i - 1) * 0.13, 0.37 - i * 0.017, 0, 0.082, 0.037, 0.082, STEEL)
            for i in range(3)
        ]
    elif index == 45:
        table(0.41, 0.41, 0.27)
        for i in range(36):
            b(
                (i % 6 - 2.5) * 0.061,
                0.300,
                (i // 6 - 2.5) * 0.061,
                0.061,
                0.012,
                0.061,
                INK if (i % 6 + i // 6) % 2 else CREAM,
            )
        for i in range(4):
            r((i - 1.5) * 0.062, 0.33, -0.10, 0.035, 0.072, 0.035, RED)
    elif index == 46:
        stand(0.34)
        b(0, 0.43, 0, 0.35, 0.23, 0.04, INK, (-12, 0, 0))
        panel(0, 0.44, 0.038, 0.28, 0.17, CREAM)
        [panel(0, 0.39 + i * 0.028, 0.056, 0.21, 0.009, INK) for i in range(4)]
    elif index == 47:
        stand(0.17)
        r(0, 0.265, 0, 0.34, 0.16, 0.34, RED)
        r(0, 0.356, 0, 0.35, 0.022, 0.35, CREAM)
        [
            b(s * 0.035, 0.38, 0, 0.022, 0.02, 0.36, WOOD, (0, s * 28, 0))
            for s in [-1, 1]
        ]
    elif index == 48:
        stand(0.44)
        b(0, 0.46, 0, 0.43, 0.027, 0.028, STEEL)
        b(0.16, 0.49, 0, 0.092, 0.084, 0.025, TEAL)
        r(
            -0.19,
            0.46,
            0,
            0.11,
            0.11,
            0.03,
            GOLD,
            [(-0.5, 0.04), (0.5, 1)],
            3,
            angle=(0, 0, 90),
        )
    return m


def clapper():
    m = Model()
    m.box(0, 0.025, 0, 0.48, 0.05, 0.22, WOOD)
    m.box(0, 0.22, 0, 0.41, 0.34, 0.064, INK)
    m.box(0, 0.448, 0, 0.43, 0.055, 0.068, INK, (0, 0, 12))
    for i in range(4):
        m.box(
            -0.15 + i * 0.096,
            0.416 + i * 0.020,
            0.038,
            0.048,
            0.043,
            0.012,
            CREAM,
            (0, 0, -15),
        )
        m.box(0, 0.14 + i * 0.042, 0.038, 0.30 - i * 0.024, 0.01, 0.014, CREAM)
    return m
