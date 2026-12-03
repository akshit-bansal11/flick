//! Screen capture of the monitor under a point.

use image::RgbaImage;

use crate::error::SnipError;
use crate::imaging;

/// One captured monitor.
pub struct Shot {
    /// Opaque RGBA pixels of the whole monitor.
    pub image: RgbaImage,
    /// Monitor top-left in physical pixels of the virtual desktop.
    pub origin: (i32, i32),
    /// Device pixels per logical pixel (1.0 at 100% scaling).
    pub scale: f64,
    /// Size of `image` in physical pixels.
    pub size: (u32, u32),
}

fn scale_of(m: &xcap::Monitor) -> f64 {
    m.scale_factor()
        .ok()
        .map(f64::from)
        .filter(|s| s.is_finite() && *s > 0.0)
        .unwrap_or(1.0)
}

/// xcap's Linux `from_point` multiplies its argument by the scale while the cursor is already physical,
/// so match the point against each monitor's logical rect instead.
#[cfg(target_os = "linux")]
fn monitor_at(x: i32, y: i32) -> Option<xcap::Monitor> {
    xcap::Monitor::all().ok()?.into_iter().find(|m| {
        let s = scale_of(m);
        let (px, py) = (f64::from(x) / s, f64::from(y) / s);
        match (m.x(), m.y(), m.width(), m.height()) {
            (Ok(mx), Ok(my), Ok(w), Ok(h)) => {
                let (mx, my) = (f64::from(mx), f64::from(my));
                px >= mx && px < mx + f64::from(w) && py >= my && py < my + f64::from(h)
            }
            _ => false,
        }
    })
}

#[cfg(not(target_os = "linux"))]
fn monitor_at(x: i32, y: i32) -> Option<xcap::Monitor> {
    xcap::Monitor::from_point(x, y).ok()
}

/// A refusal by the OS reads as "access denied" or "permission" in xcap's messages.
fn map_error(e: &xcap::XCapError) -> SnipError {
    let msg = e.to_string();
    let lower = msg.to_lowercase();
    if lower.contains("denied") || lower.contains("permission") || lower.contains("not permitted") {
        SnipError::PermissionDenied
    } else {
        SnipError::Capture(msg)
    }
}

// ponytail: captures only the monitor under the point; upgrade: stitch `Monitor::all()`.
/// Captures the monitor containing the physical point `(x, y)` (the cursor). Falls back to the
/// primary monitor when no monitor contains the point.
pub fn capture_at(x: i32, y: i32) -> Result<Shot, SnipError> {
    let monitor = match monitor_at(x, y) {
        Some(m) => m,
        None => {
            let all = xcap::Monitor::all().map_err(|e| map_error(&e))?;
            let primary = all
                .iter()
                .position(|m| m.is_primary().unwrap_or(false))
                .unwrap_or(0);
            all.into_iter().nth(primary).ok_or(SnipError::NoMonitor)?
        }
    };
    let mut image = monitor.capture_image().map_err(|e| map_error(&e))?;
    imaging::make_opaque(&mut image);
    let scale = scale_of(&monitor);
    let (mx, my) = (monitor.x().unwrap_or(0), monitor.y().unwrap_or(0));
    // xcap reports macOS and Linux origins in logical points, Windows origins in physical pixels.
    let origin = if cfg!(windows) {
        (mx, my)
    } else {
        (
            (f64::from(mx) * scale).round() as i32,
            (f64::from(my) * scale).round() as i32,
        )
    };
    let size = image.dimensions();
    Ok(Shot {
        image,
        origin,
        scale,
        size,
    })
}
