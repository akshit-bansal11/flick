//! Translate (`?=`): typed text goes to the user's AI provider on Enter and comes back as a natural
//! and a literal translation. The feature holds no query rows; it only gates the shell's
//! `translate_text` command, which runs while [`is_running`] is true.

use crate::ctx::FeatureCtx;
use crate::error::FeatureError;
use crate::feature::Feature;
use crate::schema::SettingsSchema;
use async_trait::async_trait;
use launcher_core::{Action, Input, Item, Mode, Outcome};
use std::sync::atomic::{AtomicBool, Ordering};

static RUNNING: AtomicBool = AtomicBool::new(false);

/// True between `start` and `stop`; the shell translates only then.
pub fn is_running() -> bool {
    RUNNING.load(Ordering::Acquire)
}

/// The Translate feature.
#[derive(Default)]
pub struct Translate;

#[async_trait]
impl Feature for Translate {
    fn id(&self) -> &'static str {
        "translate"
    }
    fn title(&self) -> &'static str {
        "Translate"
    }
    fn version_tag(&self) -> &'static str {
        "v0.0.1"
    }
    fn description(&self) -> &'static str {
        "Type `?=` and some text, then press Enter to translate it with your AI provider, on the model you picked in Settings or else the cheapest one that qualifies. Nothing is sent while you type."
    }
    fn default_enabled(&self) -> bool {
        true
    }
    fn modes(&self) -> &'static [Mode] {
        &[]
    }
    fn settings_schema(&self) -> SettingsSchema {
        SettingsSchema { fields: vec![] }
    }
    fn start(&self, _ctx: FeatureCtx) -> Result<(), FeatureError> {
        RUNNING.store(true, Ordering::Release);
        Ok(())
    }
    fn stop(&self) {
        RUNNING.store(false, Ordering::Release);
    }
    fn query(&self, _input: &Input) -> Vec<Item> {
        Vec::new()
    }
    async fn execute(&self, _item: &Item, _action: Action) -> Result<Outcome, FeatureError> {
        Err(FeatureError::Other("unsupported action".into()))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn gate_only_and_on_by_default() {
        assert!(Translate.modes().is_empty());
        assert!(Translate.default_enabled());
    }

    #[test]
    fn running_follows_stop() {
        RUNNING.store(true, Ordering::Release);
        Translate.stop();
        assert!(!is_running());
    }
}
