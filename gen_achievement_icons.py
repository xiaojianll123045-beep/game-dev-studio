from PIL import Image, ImageDraw, ImageFont
import os, re, hashlib

OUTPUT_DIR = "achievement_icons"
FONT_EMOJI = "C:/Windows/Fonts/seguiemj.ttf"
FONT_TEXT = "C:/Windows/Fonts/msyh.ttc"
ICON_SIZE = 256
EMOJI_SIZE = 100
TEXT_SIZE = 22

ACHIEVEMENTS = [
    "🎯 五万分之一", "🎮 初出茅庐", "🌟 一鸣惊人", "💎 百万销量", "👑 千万俱乐部",
    "🏆 神作降临", "评分过80", "📚 高产似母猪", "🏭 游戏工厂",
    "⏰ 十年老店", "🐢 老乌龟", "💰 亿万富翁", "👥 大公司",
    "🔧 引擎大师", "🧠 全知全能", "❤️ 百万粉丝",
    "🪨 原始人", "🎸 独奏者", "⚡ 闪电侠", "🔥 疯狂烧钱",
    "🧹 洁癖患者", "🤫 口碑相传", "🌍 开源斗士", "🎭 全能导演",
    "🗑️ 你是认真的吗？", "💸 破产边缘", "🙅 孤高の工作室",
    "🎯 巧合？", "😱 背叛", "📜 律师函", "🧊 Man!",
    "🐛 Bug就是特性", "🆓 免费才是最贵的", "💻 相信代码",
    "⏰ 996福报", "♻️ 冷饭大师", "🍀 Lucky 7", "🏢 知名工作室",
    "🤲 我全都要", "⏳ 下次一定", "😤 友商是SB",
    "😭 我哭了，我装的", "🙉 抛开事实不谈", "🙏 YYDS",
    "💔 破防了", "🗑️ 摆烂", "🎵 送别", "🛌 躺平", "🎬 致敬传奇",
]

def bg_color(name):
    h = int(hashlib.md5(name.encode()).hexdigest()[:6], 16)
    return (h >> 16 & 0xff, h >> 8 & 0xff, h & 0xff)

def extract_emoji(s):
    emoji = ""
    for ch in s:
        cp = ord(ch)
        if (cp >= 0x1F300 and cp <= 0x1F9FF) or (cp >= 0x2600 and cp <= 0x27BF) or \
           (cp >= 0x2300 and cp <= 0x23FF) or (cp >= 0xFE00 and cp <= 0xFE0F) or \
           (cp >= 0x200D and cp <= 0x200D) or (cp >= 0x1F1E0 and cp <= 0x1F1FF) or \
           (cp >= 0x1FA00 and cp <= 0x1FA6F) or (cp >= 0x1FB00 and cp <= 0x1FBFF) or \
           (cp >= 0x2702 and cp <= 0x27B0) or cp == 0x00A9 or cp == 0x00AE or \
           (cp >= 0x2934 and cp <= 0x2935) or (cp >= 0x25AA and cp <= 0x25FE) or \
           (cp >= 0x2B05 and cp <= 0x2B55):
            emoji += ch
    return emoji

def render_emoji_chunk(draw, emoji, cx, cy, font, color="white"):
    bbox = draw.textbbox((0, 0), emoji, font=font)
    ew = bbox[2] - bbox[0]
    eh = bbox[3] - bbox[1]
    draw.text((cx - ew / 2, cy - eh / 2 - 5), emoji, font=font, fill=color)

def gray_color(c):
    g = int(c[0] * 0.299 + c[1] * 0.587 + c[2] * 0.114)
    return (g, g, g)

def make_icon(name, gray=False):
    img = Image.new("RGBA", (ICON_SIZE, ICON_SIZE))
    draw = ImageDraw.Draw(img)

    c = bg_color(name)
    if gray:
        c = gray_color(c)

    draw.rounded_rectangle([(8, 8), (ICON_SIZE - 8, ICON_SIZE - 8)], radius=32, fill=c)

    text_color = (180, 180, 180) if gray else "white"
    emoji = extract_emoji(name)
    if emoji:
        render_emoji_chunk(draw, emoji, ICON_SIZE / 2, ICON_SIZE / 2 - 15, font_e, text_color)

    try:
        draw.text((ICON_SIZE / 2, ICON_SIZE - 50), name, font=font_t, fill=text_color, anchor="mt")
    except TypeError:
        tw, th = draw.textbbox((0, 0), name, font=font_t)[2:4]
        draw.text(((ICON_SIZE - tw) / 2, ICON_SIZE - 50 - th / 2), name, font=font_t, fill=text_color)

    return img

def safe_name(name):
    n = name.replace("?", "").replace("?", "").replace("!", "").replace(":", "").replace("/", "_").replace("\\", "_")
    return re.sub(r'[<>:"/\\|*]', '_', n)

os.makedirs(OUTPUT_DIR, exist_ok=True)

font_e = ImageFont.truetype(FONT_EMOJI, EMOJI_SIZE)
try:
    font_t = ImageFont.truetype(FONT_TEXT, TEXT_SIZE)
except Exception:
    font_t = ImageFont.load_default()

for name in ACHIEVEMENTS:
    safe = safe_name(name)

    color_img = make_icon(name, gray=False)
    color_img.save(os.path.join(OUTPUT_DIR, f"{safe}_color.png"), "PNG")
    gray_img = make_icon(name, gray=True)
    gray_img.save(os.path.join(OUTPUT_DIR, f"{safe}_gray.png"), "PNG")
    print(f"  {name}")

print(f"\nDone! {len(ACHIEVEMENTS)} × 2 = {len(ACHIEVEMENTS) * 2} icons saved to '{OUTPUT_DIR}/'")
