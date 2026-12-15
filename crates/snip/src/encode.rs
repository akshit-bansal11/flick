//! Screenshot file formats: PNG, JPEG, WebP (lossless) and BMP.

use image::codecs::bmp::BmpEncoder;
use image::codecs::jpeg::JpegEncoder;
use image::codecs::png::PngEncoder;
use image::codecs::webp::WebPEncoder;
use image::{DynamicImage, ExtendedColorType, ImageEncoder, RgbaImage};

use crate::error::SnipError;

/// A screenshot file format.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Format {
    /// Lossless, keeps alpha. The default.
    Png,
    /// Lossy, `quality` 1-100, alpha dropped.
    Jpg,
    /// Lossless only; `quality` does not apply.
    Webp,
    /// Uncompressed.
    Bmp,
}

impl Format {
    /// The format named by a config value (`png`, `jpg`, `webp`, `bmp`); `None` for anything else.
    pub fn parse(s: &str) -> Option<Self> {
        match s {
            "png" => Some(Self::Png),
            "jpg" => Some(Self::Jpg),
            "webp" => Some(Self::Webp),
            "bmp" => Some(Self::Bmp),
            _ => None,
        }
    }

    /// File extension, without the dot.
    pub fn ext(self) -> &'static str {
        match self {
            Self::Png => "png",
            Self::Jpg => "jpg",
            Self::Webp => "webp",
            Self::Bmp => "bmp",
        }
    }

    /// MIME type.
    pub fn mime(self) -> &'static str {
        match self {
            Self::Png => "image/png",
            Self::Jpg => "image/jpeg",
            Self::Webp => "image/webp",
            Self::Bmp => "image/bmp",
        }
    }
}

/// Encodes `img` as `format`. `quality` is clamped to 1..=100 and used by JPEG only.
pub fn encode(img: &RgbaImage, format: Format, quality: u8) -> Result<Vec<u8>, SnipError> {
    let (w, h) = img.dimensions();
    let mut out = Vec::new();
    let (raw, rgba) = (img.as_raw(), ExtendedColorType::Rgba8);
    let done = match format {
        Format::Png => PngEncoder::new(&mut out).write_image(raw, w, h, rgba),
        Format::Webp => WebPEncoder::new_lossless(&mut out).write_image(raw, w, h, rgba),
        Format::Bmp => BmpEncoder::new(&mut out).write_image(raw, w, h, rgba),
        Format::Jpg => {
            let rgb = DynamicImage::ImageRgba8(img.clone()).into_rgb8();
            JpegEncoder::new_with_quality(&mut out, quality.clamp(1, 100)).write_image(
                rgb.as_raw(),
                w,
                h,
                ExtendedColorType::Rgb8,
            )
        }
    };
    done.map_err(|e| SnipError::Encode(e.to_string()))?;
    Ok(out)
}

#[cfg(test)]
mod tests {
    use super::*;
    use image::Rgba;

    fn noisy() -> RgbaImage {
        RgbaImage::from_fn(64, 48, |x, y| {
            Rgba([(x * 4) as u8, (y * 5) as u8, ((x * y) % 256) as u8, 255])
        })
    }

    #[test]
    fn each_format_decodes_to_the_same_size() {
        for f in [Format::Png, Format::Jpg, Format::Webp, Format::Bmp] {
            let bytes = encode(&noisy(), f, 90).expect("encodes");
            let back = image::load_from_memory(&bytes).expect("decodes");
            assert_eq!((back.width(), back.height()), (64, 48), "{f:?}");
        }
    }

    #[test]
    fn magic_bytes() {
        let img = noisy();
        let head = |f| encode(&img, f, 90).expect("encodes");
        assert!(head(Format::Png).starts_with(b"\x89PNG"));
        assert!(head(Format::Jpg).starts_with(&[0xFF, 0xD8, 0xFF]));
        let webp = head(Format::Webp);
        assert!(webp.starts_with(b"RIFF") && &webp[8..12] == b"WEBP");
        assert!(head(Format::Bmp).starts_with(b"BM"));
    }

    #[test]
    fn webp_is_lossless() {
        let img = noisy();
        let bytes = encode(&img, Format::Webp, 1).expect("encodes");
        let back = image::load_from_memory(&bytes)
            .expect("decodes")
            .into_rgba8();
        assert_eq!(back, img);
    }

    #[test]
    fn jpeg_quality_changes_size() {
        let img = noisy();
        let low = encode(&img, Format::Jpg, 10).expect("encodes").len();
        let high = encode(&img, Format::Jpg, 100).expect("encodes").len();
        assert!(low < high, "{low} >= {high}");
        // Out-of-range quality is clamped, not an error.
        assert!(encode(&img, Format::Jpg, 0).is_ok());
    }

    #[test]
    fn parse_names() {
        assert_eq!(Format::parse("webp"), Some(Format::Webp));
        assert_eq!(Format::parse("gif"), None);
        assert_eq!(Format::parse("PNG"), None);
        for f in [Format::Png, Format::Jpg, Format::Webp, Format::Bmp] {
            assert_eq!(Format::parse(f.ext()), Some(f));
            assert!(f.mime().starts_with("image/"));
        }
    }
}
