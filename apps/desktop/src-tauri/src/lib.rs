//! Tauri shell for the launcher.
pub mod autostart;
mod commands;
mod error;
mod explain;
mod hotkey;
mod icons;
mod logging;
mod meta_store;
mod migrate_snipslate;
mod nlhost;
mod recording;
mod snip;
mod snip_ai;
mod state;
mod tray;
mod update;
mod window;

use tauri::Manager;

/// Builds and runs the Tauri application; logs and exits nonzero on failure.
pub fn run() {
    state::mark_start();
    logging::install_panic_hook();
    let log_dir = launcher_core::config::local_data_dir()
        .ok()
        .map(|d| d.join("logs"));
    // Held for the app's lifetime; flushes on drop.
    let _log_guard = match logging::init(log_dir) {
        Ok(g) => Some(g),
        Err(err) => {
            eprintln!("logging init failed: {err}");
            None
        }
    };
    let context = tauri::generate_context!();
    #[cfg(feature = "e2e")]
    let context = window::with_e2e_args(context);
    let result = tauri::Builder::default()
        .plugin(tauri_plugin_single_instance::init(|app, _args, _cwd| {
            tray::show_launcher(app, "second-instance");
        }))
        .plugin(tauri_plugin_autostart::init(
            tauri_plugin_autostart::MacosLauncher::LaunchAgent,
            None,
        ))
        .plugin(tauri_plugin_clipboard_manager::init())
        .plugin(tauri_plugin_notification::init())
        .plugin(tauri_plugin_updater::Builder::new().build())
        .plugin(hotkey::plugin())
        .setup(|app| {
            state::phase("setup start");
            window::setup(app)?;
            state::phase("launcher window ready");
            state::init(app)?;
            hotkey::set_record_stop_hook(recording::stop);
            state::start(app.handle());
            tray::setup(app)?;
            state::phase("tray built");
            update::start(app.handle());
            migrate_snipslate::start(app.handle());
            // A conflict is already logged and emitted; fall back to the default.
            let saved = app
                .state::<std::sync::Arc<state::AppState>>()
                .config
                .load()
                .general
                .hotkey
                .clone();
            if hotkey::rebind_launcher(app.handle(), &saved).is_err() && saved != hotkey::DEFAULT {
                tracing::warn!(saved, "saved hotkey failed, using default");
                let _ = hotkey::rebind_launcher(app.handle(), hotkey::DEFAULT);
            }
            state::phase("hotkey registered");
            let first_run_done = app
                .state::<std::sync::Arc<state::AppState>>()
                .config
                .load()
                .general
                .first_run_done;
            if !first_run_done {
                // Off the ready path: window creation blocks on the main thread's loop.
                let handle = app.handle().clone();
                tauri::async_runtime::spawn(async move {
                    if let Err(err) = tray::open_settings_window(&handle, Some("first-run")) {
                        tracing::warn!(%err, "opening first-run failed");
                    }
                    state::phase("first-run window built");
                });
            }
            state::phase("ready");
            Ok(())
        })
        .invoke_handler(tauri::generate_handler![
            window::report_shown,
            window::hide_launcher,
            tray::open_settings,
            tray::tray_action,
            update::get_update_status,
            update::check_for_updates,
            update::install_update,
            update::open_update_page,
            commands::search::search,
            commands::ask::ask_stream,
            commands::ask::cancel_ask,
            commands::home::home_items,
            commands::home::toggle_pin,
            commands::launch::launch,
            commands::launch::item_action,
            commands::launch::reveal,
            commands::launch::copy_path,
            commands::launch::copy_text,
            commands::launch::open_link,
            commands::launch::web_search,
            commands::providers::list_providers,
            commands::providers::probe_providers,
            commands::providers::set_provider,
            commands::providers::set_provider_order,
            commands::providers::refresh_provider_models,
            commands::models::list_models,
            commands::models::set_model_pick,
            commands::keys::get_key_bindings,
            commands::keys::set_key_bindings,
            commands::prefixes::get_prefixes,
            commands::prefixes::set_prefixes,
            commands::providers::list_thinking_modes,
            commands::providers::set_thinking_mode,
            commands::providers::set_effort,
            commands::engines::list_engines,
            commands::engines::probe_decision_engines,
            commands::engines::set_engine,
            commands::integrations::get_integrations,
            commands::integrations::set_integration,
            commands::integrations::connect_spotify,
            commands::integrations::disconnect_spotify,
            commands::integrations::test_capture_target,
            commands::secrets::set_secret,
            commands::secrets::delete_secret,
            commands::secrets::test_secret,
            commands::secrets::list_secrets,
            commands::features::list_features,
            commands::features::set_feature_enabled,
            commands::features::set_feature_options,
            commands::features::set_mode_enabled,
            commands::features::run_system_command,
            commands::firstrun::get_first_run,
            commands::firstrun::complete_first_run,
            commands::firstrun::set_tutorial_done,
            commands::settings::get_settings,
            commands::settings::set_general,
            commands::settings::get_appearance,
            commands::settings::set_appearance,
            commands::settings::set_roots,
            commands::settings::set_program_skip,
            commands::settings::clear_history,
            commands::settings::reindex,
            commands::settings::get_about,
            commands::themes::list_themes,
            commands::themes::preview_vscode_theme,
            commands::themes::save_imported_theme,
            commands::themes::delete_imported_theme,
            commands::snip_files::capture_folder_info,
            commands::snip_files::pick_capture_folder,
            commands::snip_files::open_capture_folder,
            commands::snippets::snippets_get,
            commands::snippets::snippets_save,
            commands::snippets::snippets_reveal,
            commands::clipboard::clipboard_clear,
            commands::translate::translate_text,
            commands::translate::translate_cancel,
            hotkey::set_hotkeys_paused,
            snip::snip_session,
            snip::snip_text,
            snip::snip_shot,
            snip::snip_colour,
            snip::snip_loupe,
            snip::snip_copy_text,
            snip::snip_close,
            snip_ai::snip_ai_text,
            snip_ai::snip_ai_shot,
            recording::snip_record_start,
            migrate_snipslate::take_migration_notice
        ])
        .build(context);
    match result {
        Ok(app) => app.run(|handle, event| {
            if matches!(event, tauri::RunEvent::Exit) {
                recording::stop_on_exit();
                state::shutdown(handle);
            }
        }),
        Err(err) => {
            tracing::error!(%err, "error while running the application");
            std::process::exit(1);
        }
    }
}
