"""從本機 WebP 重建頭像總覽，不連外站。執行：python scripts/avatar-overview.py。"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

root = Path(__file__).resolve().parent.parent
files = sorted((root / 'web/public/images').glob('m*-avatar-*.webp'), key=lambda p: int(p.name.split('-')[0][1:]))
canvas = Image.new('RGB', (1200, ((len(files) + 4) // 5) * 280), '#fff9f1')
draw = ImageDraw.Draw(canvas)
font = ImageFont.truetype('C:/Windows/Fonts/msjh.ttc', 20)
names = ['女孩', '男孩', '媽媽', '爸爸', '爺爺', '奶奶', '國高中女生', '國高中男生', '貓咪', '小狗', '兔子', '熊', '狐狸', '貓頭鷹', '熊貓', '企鵝', '刺蝟', '柴犬', '松鼠', '無尾熊', '水獺', '小鹿', '海豹', '倉鼠']
for index, path in enumerate(files):
    x, y = index % 5 * 240, index // 5 * 280
    canvas.paste(Image.open(path).convert('RGB').resize((224, 224)), (x + 8, y + 8))
    draw.text((x + 120, y + 240), f'M{index + 1} {names[index]}', fill='#5b5b5b', font=font, anchor='mt')
out = root / 'docs/images/issue84'
out.mkdir(parents=True, exist_ok=True)
canvas.save(out / 'avatar-overview.webp', quality=90, method=6)
for path in files[10:]:
    index = int(path.name.split('-')[0][1:])
    comparison = Image.new('RGB', (768, 280), '#fff9f1')
    for column, reference in enumerate([files[8], files[9], path]):
        comparison.paste(Image.open(reference).convert('RGB').resize((256, 256)), (column * 256, 0))
    ImageDraw.Draw(comparison).text((530, 260), f'M{index} {names[index - 1]}', fill='#5b5b5b', font=font)
    comparison.save(out / f'compare-m{index}.webp', quality=90, method=6)
