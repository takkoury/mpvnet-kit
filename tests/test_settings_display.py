"""Real ModernZ visibility, pause, lease and media handlers with an mpv host double."""
import unittest

from lua_runtime import load_lua51
from support.modernz import modernz_fixture


class SettingsDisplay(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lua = load_lua51()
        cls.source = modernz_fixture('settings_display')

    def run_case(self, name):
        self.lua.execute(self.source + '\n' + name + '()', name='settings-display/' + name)

    def test_live_pause_previews_update_real_policy_and_restore_advanced_showonpause(self):
        self.run_case('live_pause_previews_restore_policy')

    def test_modes_keep_the_bottom_bar_visible_without_changing_visibility(self):
        self.run_case('modes_and_mouse_leave')

    def test_normal_autohide_respects_mouse_and_touch_deadlines_in_milliseconds(self):
        self.run_case('auto_hide_deadlines')

    def test_explicit_modes_use_chinese_feedback_without_changing_values(self):
        self.run_case('explicit_mode_feedback')

    def test_lease_cancels_an_already_running_fade_out(self):
        self.run_case('lease_cancels_fade_out')

    def test_heartbeat_extends_only_a_live_lease_and_expires_at_three_seconds(self):
        self.run_case('renew_expiry_and_foreign_tokens')

    def test_manual_visibility_and_hide_take_precedence_over_preview(self):
        self.run_case('manual_modes_and_hide')

    def test_pause_keep_modes_restore_the_current_policy(self):
        self.run_case('pause_policy_matrix')

    def test_manual_visibility_while_paused_supersedes_the_old_restore_point(self):
        self.run_case('manual_pause_override')

    def test_manual_visibility_without_a_lease_preserves_the_existing_pause_state(self):
        self.run_case('manual_pause_without_lease')

    def test_showonpause_disabled_keeps_normal_visibility_and_pause_flags_on_release(self):
        self.run_case('pause_display_disabled')

    def test_media_events_and_shutdown_revoke_without_heartbeat_revival(self):
        self.run_case('media_shutdown_and_reopen')

    def test_media_events_and_shutdown_end_display_and_option_previews_together(self):
        self.run_case('media_ends_both_previews')

    def test_option_changes_revoke_but_other_options_keep_the_lease(self):
        self.run_case('option_changes')

    def test_idle_and_console_revoke_preview_display(self):
        self.run_case('idle_and_console')

    def test_selector_suspends_mouse_sections_without_changing_visibility(self):
        self.run_case('selector_suspends_mouse_sections_without_changing_visibility')

    def test_selector_console_handoff_defers_mouse_restore_and_ignores_stale_event(self):
        self.run_case('selector_console_handoff_defers_mouse_restore_and_ignores_stale_event')


if __name__ == '__main__':
    unittest.main()
