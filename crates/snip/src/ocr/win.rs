//! Windows' built-in text recognition. Offline, uses the user's installed language packs.

use super::{OcrError, OcrText, Rect, order_lines};
use crate::imaging;
use windows::Graphics::Imaging::{BitmapPixelFormat, SoftwareBitmap};
use windows::Media::Ocr::OcrEngine;
use windows::Storage::Streams::DataWriter;
use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize};

fn failed(e: windows::core::Error) -> OcrError {
    OcrError::Failed(e.message())
}

pub(super) fn read_text(img: &image::RgbaImage) -> Result<OcrText, OcrError> {
    // SAFETY: plain COM/WinRT apartment init on this thread. Failure means it is already
    // initialised (possibly in another mode), which is fine for blocking calls here.
    let _ = unsafe { RoInitialize(RO_INIT_MULTITHREADED) };

    let engine =
        OcrEngine::TryCreateFromUserProfileLanguages().map_err(|_| OcrError::NoLanguage)?;
    let max = OcrEngine::MaxImageDimension().map_err(failed)?;
    let img = imaging::fit_long_edge(img, max);

    let (w, h) = (img.width(), img.height());
    let mut bgra = img.as_raw().clone();
    for px in bgra.as_chunks_mut::<4>().0 {
        px.swap(0, 2);
    }

    let writer = DataWriter::new().map_err(failed)?;
    writer.WriteBytes(&bgra).map_err(failed)?;
    let buffer = writer.DetachBuffer().map_err(failed)?;
    let width = i32::try_from(w).map_err(|e| OcrError::Failed(e.to_string()))?;
    let height = i32::try_from(h).map_err(|e| OcrError::Failed(e.to_string()))?;
    let bitmap =
        SoftwareBitmap::CreateCopyFromBuffer(&buffer, BitmapPixelFormat::Bgra8, width, height)
            .map_err(failed)?;

    let result = engine
        .RecognizeAsync(&bitmap)
        .map_err(failed)?
        .join()
        .map_err(failed)?;
    let mut lines = Vec::new();
    for line in result.Lines().map_err(failed)? {
        let mut bounds: Option<(f32, f32, f32, f32)> = None;
        for word in line.Words().map_err(failed)? {
            let b = word.BoundingRect().map_err(failed)?;
            let (x1, y1) = (b.X + b.Width, b.Y + b.Height);
            bounds = Some(match bounds {
                Some((l, t, r, bt)) => (l.min(b.X), t.min(b.Y), r.max(x1), bt.max(y1)),
                None => (b.X, b.Y, x1, y1),
            });
        }
        let Some((l, t, r, b)) = bounds else {
            continue;
        };
        let rect = Rect {
            x: l,
            y: t,
            w: r - l,
            h: b - t,
        };
        lines.push((rect, line.Text().map_err(failed)?.to_string_lossy()));
    }
    Ok(OcrText::from_lines(order_lines(lines)))
}
