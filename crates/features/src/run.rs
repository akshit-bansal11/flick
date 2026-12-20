//! Runs what is typed after `>` the way Win+R does: `pwsh`, `services.msc`, `code .`. A name that
//! Windows knows ranks above near matches of the built-in commands; anything else is offered last,
//! so a misspelt command still finds its own row. Only `>` shows the row, never plain search, and
//! typed commands are kept out of usage history because they can hold a password.

use crate::ctx::{FeatureCtx, TaskScope};
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use arc_swap::ArcSwap;
use async_trait::async_trait;
use index_apps::AppsError;
use index_apps::com::ComGuard;
use index_apps::launch::LaunchKind;
use index_apps::run::{known_commands, run_typed, split_command};
use launcher_core::{Action, ActionKind, Input, Item, ItemId, ItemKind, Mode, Outcome};
use parking_lot::Mutex;
use std::collections::HashSet;
use std::sync::Arc;
use std::time::{Duration, Instant};

/// Above a prefix match (0.95), below an exact one (1.0): `explorer` runs Explorer, not
/// "Restart Explorer", while `shutdown` stays the guarded system command.
const KNOWN_SCORE: f32 = 0.97;
/// Below every real match.
const OTHER_SCORE: f32 = 0.01;
/// Shortest name that may outrank other rows; one letter is still being typed.
const MIN_KNOWN: usize = 2;
/// How old the list of known names may get before typing refreshes it in the background.
const MAX_AGE: Duration = Duration::from_secs(60);

#[derive(Default)]
struct Live {
    tasks: Option<TaskScope>,
    scanned: Option<Instant>,
}

/// Run a typed command.
#[derive(Default)]
pub struct Run {
    known: Arc<ArcSwap<HashSet<String>>>,
    live: Mutex<Live>,
}

impl Run {
    /// Starts a background scan when the list is missing or older than [`MAX_AGE`].
    fn refresh(&self) {
        let mut live = self.live.lock();
        if live.scanned.is_some_and(|t| t.elapsed() < MAX_AGE) {
            return;
        }
        let Some(tasks) = live.tasks.clone() else {
            return;
        };
        live.scanned = Some(Instant::now());
        let known = self.known.clone();
        tasks.spawn(async move {
            match tokio::task::spawn_blocking(known_commands).await {
                Ok(names) => known.store(Arc::new(names)),
                Err(err) => tracing::warn!(%err, "command name scan failed"),
            }
        });
    }
}

/// The row for typed `text`, or none when there is nothing to run.
fn row(text: &str, known: &HashSet<String>) -> Option<Item> {
    let text = text.trim();
    if text.is_empty() || text.chars().any(char::is_control) {
        return None;
    }
    // No disk access here: paths are told apart from names when the command runs.
    let (name, _) = split_command(text, |_| false);
    let is_known = name.chars().count() >= MIN_KNOWN && known.contains(&name.to_lowercase());
    Some(Item {
        id: ItemId(format!("run:{text}")),
        kind: ItemKind::Command,
        title: format!("Run {text}"),
        subtitle: "Runs what you typed, like Win+R".into(),
        icon: None,
        score: if is_known { KNOWN_SCORE } else { OTHER_SCORE },
        source: "run".into(),
        actions: vec![ActionKind::Primary, ActionKind::Admin],
        payload: serde_json::json!({ "command": text }),
    })
}

fn user_message(err: &AppsError) -> String {
    match err {
        AppsError::Launch { name, .. } if err.is_not_found() => {
            format!("Windows cannot find “{name}”. Check the name and try again.")
        }
        AppsError::Launch { name, source } => {
            format!("Could not run “{name}”: {}", source.message())
        }
        other => format!("Could not run that: {other}"),
    }
}

#[async_trait]
impl Feature for Run {
    fn id(&self) -> &'static str {
        "run"
    }
    fn title(&self) -> &'static str {
        "Run a command"
    }
    fn version_tag(&self) -> &'static str {
        "v1.0.1"
    }
    fn description(&self) -> &'static str {
        "Runs any program or command you type, like Win+R."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[Mode::Command]
    }
    fn named_only(&self) -> bool {
        true
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema::default()
    }
    fn start(&self, ctx: FeatureCtx) -> Result<(), FeatureError> {
        *self.live.lock() = Live {
            tasks: Some(ctx.tasks),
            scanned: None,
        };
        self.refresh();
        Ok(())
    }
    fn stop(&self) {
        *self.live.lock() = Live::default();
        self.known.store(Arc::default());
    }
    async fn prepare(&self, _input: &Input) {
        self.refresh();
    }
    fn query(&self, input: &Input) -> Vec<Item> {
        row(&input.text, &self.known.load()).into_iter().collect()
    }
    async fn execute(&self, item: &Item, action: Action) -> Result<Outcome, FeatureError> {
        let how = match action.kind {
            ActionKind::Primary => LaunchKind::Normal,
            ActionKind::Admin => LaunchKind::Admin,
            _ => return Err(FeatureError::Other("unsupported action".into())),
        };
        let text = item.payload["command"]
            .as_str()
            .ok_or_else(|| FeatureError::Other("nothing to run".into()))?
            .to_owned();
        let ran = tokio::task::spawn_blocking(move || {
            let _com = ComGuard::new().map_err(AppsError::Enumerate)?;
            run_typed(&text, how)
        })
        .await
        .map_err(|e| FeatureError::Other(e.to_string()))?;
        match ran {
            Ok(()) => Ok(Outcome::HideLauncher),
            // The UAC prompt was dismissed: stay open.
            Err(AppsError::Cancelled) => Ok(Outcome::Done),
            Err(e) => Err(FeatureError::Other(user_message(&e))),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn known() -> HashSet<String> {
        ["pwsh", "services.msc", "w"].map(String::from).into()
    }

    #[test]
    fn a_known_name_outranks_near_matches_with_or_without_arguments() {
        for text in ["pwsh", " PWSH ", "pwsh -NoLogo", "services.msc"] {
            let it = row(text, &known()).unwrap();
            assert_eq!(it.score, KNOWN_SCORE, "{text}");
            assert_eq!(it.payload["command"], text.trim());
        }
    }

    #[test]
    fn anything_else_is_offered_last() {
        for text in ["slep", "w", "pws", r"C:\tools\x.exe -a"] {
            assert_eq!(row(text, &known()).unwrap().score, OTHER_SCORE, "{text}");
        }
    }

    #[test]
    fn nothing_to_run_gives_no_row() {
        for text in ["", "   ", "a\nb"] {
            assert!(row(text, &known()).is_none(), "{text:?}");
        }
    }

    #[test]
    fn elevation_is_offered() {
        let it = row("pwsh", &known()).unwrap();
        assert_eq!(it.actions, [ActionKind::Primary, ActionKind::Admin]);
    }
}
