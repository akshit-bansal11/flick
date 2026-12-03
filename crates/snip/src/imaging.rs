//! Pixel helpers: resize, crop, encode, and the checks the snip flow needs.

use std::borrow::Cow;

use image::imageops::FilterType;
use image::{DynamicImage, ExtendedColorType, ImageEncoder, RgbaImage};

use crate::error::SnipError;
use crate::geometry::PixelRect;

/// Long edge the vision APIs accept without server-side resizing.
pub const API_MAX_EDGE: u32 = 1568;

/// True when nearly every sampled pixel is black, which is what protected (DRM) video looks like in a capture.
// ponytail: samples a ~100x100 grid; a black terminal with a few words can trip it, so callers offer "Send anyway".
pub fn is_mostly_black(img: &RgbaImage) -> bool {
    let (width, height) = img.dimensions();
    let step_x = usize::max(1, (width / 100) as usize);
    let step_y = usize::max(1, (height / 100) as usize);
    let mut total = 0usize;
    let mut dark = 0usize;
    for y in (0..height as usize).step_by(step_y) {
        for x in (0..width as usize).step_by(step_x) {
            let [r, g, b, _] = img.get_pixel(x as u32, y as u32).0;
            total += 1;
            if u32::from(r) + u32::from(g) + u32::from(b) <= 24 {
                dark += 1;
            }
        }
    }
    total > 0 && dark as f64 >= total as f64 * 0.99
}

/// Returns `img` unchanged when its long edge is already within `max_edge`, otherwise a Lanczos3 resize.
pub fn fit_long_edge(img: &RgbaImage, max_edge: u32) -> Cow<'_, RgbaImage> {
    let (width, height) = img.dimensions();
    let long_edge = width.max(height);
    if long_edge <= max_edge {
        return Cow::Borrowed(img);
    }
    let scale = f64::from(max_edge) / f64::from(long_edge);
    let new_width = u32::max(1, (f64::from(width) * scale).round() as u32);
    let new_height = u32::max(1, (f64::from(height) * scale).round() as u32);
    Cow::Owned(image::imageops::resize(
        img,
        new_width,
        new_height,
        FilterType::Lanczos3,
    ))
}

/// PNG bytes for the API: scaled to `API_MAX_EDGE`, alpha dropped.
pub fn to_png(img: &RgbaImage) -> Result<Vec<u8>, SnipError> {
    let scaled = fit_long_edge(img, API_MAX_EDGE).into_owned();
    let (width, height) = scaled.dimensions();
    let rgb = DynamicImage::ImageRgba8(scaled).into_rgb8();
    let mut out = Vec::new();
    image::codecs::png::PngEncoder::new(&mut out)
        .write_image(rgb.as_raw(), width, height, ExtendedColorType::Rgb8)
        .map_err(|e| SnipError::Encode(e.to_string()))?;
    Ok(out)
}

/// Screen pixels are opaque. GDI leaves the fourth byte undefined (0 with HDR on), and
/// xcap only fixes that on Windows 7, so a raw capture can be partly transparent.
pub fn make_opaque(img: &mut RgbaImage) {
    for px in img.pixels_mut() {
        px.0[3] = 255;
    }
}

/// Copies `rect` out of `img`; the part outside the image is dropped.
pub fn crop(img: &RgbaImage, rect: PixelRect) -> RgbaImage {
    image::imageops::crop_imm(img, rect.x, rect.y, rect.w, rect.h).to_image()
}

/// RGB of the pixel at `(x, y)`, or `None` outside the image. For the colour picker.
pub fn pixel(img: &RgbaImage, x: u32, y: u32) -> Option<[u8; 3]> {
    let [r, g, b, _] = img.get_pixel_checked(x, y)?.0;
    Some([r, g, b])
}

#[cfg(test)]
mod tests {
    use super::*;
    use image::Rgba;

    #[test]
    fn make_opaque_keeps_colour_and_sets_alpha() {
        let mut img = RgbaImage::from_pixel(3, 2, Rgba([10, 20, 30, 0]));
        make_opaque(&mut img);
        assert!(img.pixels().all(|p| p.0 == [10, 20, 30, 255]));
    }

    const BLACK: Rgba<u8> = Rgba([0, 0, 0, 255]);
    const WHITE: Rgba<u8> = Rgba([255, 255, 255, 255]);

    #[test]
    fn all_black_is_blank() {
        let img = RgbaImage::from_pixel(400, 200, BLACK);
        assert!(is_mostly_black(&img));
    }

    #[test]
    fn black_with_visible_text_area_is_not_blank() {
        let img = RgbaImage::from_fn(400, 200, |_, y| if y < 40 { WHITE } else { BLACK });
        assert!(!is_mostly_black(&img));
    }

    #[test]
    fn dark_theme_is_not_blank() {
        let img = RgbaImage::from_pixel(400, 200, Rgba([30, 30, 30, 255]));
        assert!(!is_mostly_black(&img));
    }

    #[test]
    fn to_png_scales_the_long_edge_down() {
        let img = RgbaImage::from_pixel(3000, 1000, WHITE);
        let png = to_png(&img).expect("encodes");
        let decoded = image::load_from_memory(&png).expect("decodes");
        assert_eq!((decoded.width(), decoded.height()), (1568, 523));
    }

    #[test]
    fn to_png_keeps_small_images_as_is() {
        let img = RgbaImage::from_pixel(300, 120, WHITE);
        let png = to_png(&img).expect("encodes");
        let decoded = image::load_from_memory(&png).expect("decodes");
        assert_eq!((decoded.width(), decoded.height()), (300, 120));
    }

    #[test]
    fn crop_copies_the_rect() {
        let img = RgbaImage::from_fn(10, 10, |x, _| Rgba([x as u8, 0, 0, 255]));
        let out = crop(
            &img,
            PixelRect {
                x: 3,
                y: 2,
                w: 4,
                h: 5,
            },
        );
        assert_eq!(out.dimensions(), (4, 5));
        assert_eq!(out.get_pixel(0, 0).0, [3, 0, 0, 255]);
        assert_eq!(out.get_pixel(3, 4).0, [6, 0, 0, 255]);
    }

    #[test]
    fn pixel_reads_rgb_and_bounds_checks() {
        let img = RgbaImage::from_pixel(2, 2, Rgba([1, 2, 3, 255]));
        assert_eq!(pixel(&img, 1, 1), Some([1, 2, 3]));
        assert_eq!(pixel(&img, 2, 0), None);
        assert_eq!(pixel(&img, 0, 2), None);
    }
}
