"""生成「一维PC工具箱」原创程序图标：蓝色圆角方块 + 白色显示器轮廓，屏幕中是一笔「一」。

只用两种颜色（品牌蓝渐变 + 白色），无任何第三方素材。
用法：python tools/make_icon.py（需要 pillow、numpy）
输出：src/YiWeiPCToolbox/Assets/app.ico（16/24/32/48/64/128/256）、app-256.png、assets/icon.png、docs/logo.png
"""
import os
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "src", "YiWeiPCToolbox", "Assets")
S = 1024
C1, C2 = (64, 132, 255), (29, 78, 216)  # 品牌蓝：浅 → 深


def squircle_mask(size, n=5.0, inset=40):
    y, x = np.mgrid[0:size, 0:size].astype(np.float64)
    c = (size - 1) / 2
    r = size / 2 - inset
    d = np.abs((x - c) / r) ** n + np.abs((y - c) / r) ** n
    return np.clip((1 - d) * r / (n * 1.2) + 0.5, 0, 1)


def background(size):
    y, x = np.mgrid[0:size, 0:size] / (size - 1)
    t = np.clip(0.65 * y + 0.35 * x, 0, 1)[..., None]
    return np.array(C1) * (1 - t) + np.array(C2) * t


def render():
    k = 2
    col = background(S)
    m = squircle_mask(S)
    base = np.zeros((S, S, 4))
    base[..., :3] = col
    base[..., 3] = 255
    out = Image.fromarray(base.astype(np.uint8), "RGBA")

    hi = Image.new("L", (S * k, S * k), 0)
    d = ImageDraw.Draw(hi)
    d.rounded_rectangle([212 * k, 250 * k, 812 * k, 666 * k], radius=76 * k, fill=255)   # 屏幕
    d.rounded_rectangle([392 * k, 724 * k, 632 * k, 790 * k], radius=33 * k, fill=255)   # 底座
    cut = Image.new("L", (S * k, S * k), 0)
    ImageDraw.Draw(cut).rounded_rectangle([332 * k, 416 * k, 692 * k, 500 * k], radius=42 * k, fill=255)  # 「一」
    mark = hi.resize((S, S), Image.LANCZOS)
    cutm = cut.resize((S, S), Image.LANCZOS)

    shadow = Image.new("RGBA", (S, S), (10, 30, 90, 0))
    shadow.putalpha(mark.filter(ImageFilter.GaussianBlur(20)).point(lambda v: int(v * 0.35)))
    shadow = shadow.transform(shadow.size, Image.AFFINE, (1, 0, 0, 0, 1, -16))
    out.alpha_composite(shadow)
    out.paste(Image.new("RGBA", (S, S), (255, 255, 255, 255)), (0, 0), mark)
    out.paste(Image.fromarray(np.dstack([col, np.full((S, S), 255)]).astype(np.uint8), "RGBA"), (0, 0), cutm)
    a = np.array(out)
    a[..., 3] = (m * 255).astype(np.uint8)
    return Image.fromarray(a)


def main():
    img = render()
    os.makedirs(ASSETS, exist_ok=True)
    os.makedirs(os.path.join(ROOT, "assets"), exist_ok=True)
    os.makedirs(os.path.join(ROOT, "docs"), exist_ok=True)
    img256 = img.resize((256, 256), Image.LANCZOS)
    img256.save(os.path.join(ASSETS, "app-256.png"))
    img.resize((512, 512), Image.LANCZOS).save(os.path.join(ROOT, "assets", "icon.png"))
    img.resize((512, 512), Image.LANCZOS).save(os.path.join(ROOT, "docs", "logo.png"))
    sizes = [16, 24, 32, 48, 64, 128, 256]
    frames = [img.resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(os.path.join(ASSETS, "app.ico"), format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    print("图标已生成")


if __name__ == "__main__":
    main()
