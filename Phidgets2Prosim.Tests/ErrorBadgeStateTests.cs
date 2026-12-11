using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>The taskbar error badge: set by a new error or the dashboard turning Failed, cleared by either being dealt with.</summary>
    public class ErrorBadgeStateTests
    {
        [Fact]
        public void Starts_hidden_and_stays_hidden_while_all_is_well()
        {
            var b = new ErrorBadgeState();
            Assert.False(b.Showing);
            Assert.False(b.OnStatus(false));
            Assert.False(b.OnLogErrors(0));
        }

        [Fact]
        public void A_logged_error_shows_it_and_clearing_the_log_hides_it()
        {
            var b = new ErrorBadgeState();
            Assert.True(b.OnLogErrors(1));
            Assert.True(b.OnLogErrors(3));
            Assert.False(b.OnLogErrors(0));
        }

        [Fact]
        public void A_failed_status_shows_it_and_recovering_hides_it_even_with_errors_left_in_the_log()
        {
            var b = new ErrorBadgeState();
            b.OnLogErrors(2);                 // the outage logged errors
            Assert.True(b.OnStatus(true));
            Assert.True(b.OnStatus(true));    // still failed on the next tick
            Assert.False(b.OnStatus(false));  // the hub came back
            Assert.False(b.OnStatus(false));
        }

        [Fact]
        public void Clearing_the_log_hides_it_while_the_status_is_still_failed_until_something_new_happens()
        {
            var b = new ErrorBadgeState();
            b.OnStatus(true);
            b.OnLogErrors(1);
            Assert.False(b.OnLogErrors(0));   // acknowledged
            Assert.False(b.OnStatus(true));   // same problem, no new event
            Assert.True(b.OnLogErrors(1));    // a new error
        }

        [Fact]
        public void A_new_failure_after_recovering_shows_it_again()
        {
            var b = new ErrorBadgeState();
            b.OnStatus(true);
            b.OnStatus(false);
            Assert.True(b.OnStatus(true));
        }

        [Fact]
        public void An_ok_status_does_not_hide_a_new_log_error()
        {
            var b = new ErrorBadgeState();
            b.OnLogErrors(1);
            Assert.True(b.OnStatus(false));   // the status never failed: nothing recovered
        }
    }
}
