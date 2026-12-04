using System;
using System.Collections.Generic;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>User variables: the in-process bus linking inputs, outputs and the parking-brake logic.</summary>
    public class VariableManagerTests
    {
        [Fact]
        public void Unknown_variable_reads_as_zero()
            => Assert.Equal(0, VariableManager.Get(Sim.UniqueVar()));

        [Fact]
        public void Set_then_Get_round_trips()
        {
            var v = Sim.UniqueVar();
            VariableManager.Set(v, 42);
            Assert.Equal(42, VariableManager.Get(v));
            VariableManager.Set(v, -7);
            Assert.Equal(-7, VariableManager.Get(v));
        }

        [Fact]
        public void Subscribers_are_notified_with_name_and_value()
        {
            var v = Sim.UniqueVar();
            var seen = new List<(string, int)>();
            using (VariableManager.Subscribe(v, (n, x) => seen.Add((n, x))))
            {
                VariableManager.Set(v, 1);
                VariableManager.Set(v, 0);
            }
            Assert.Equal(new[] { (v, 1), (v, 0) }, seen);
        }

        [Fact]
        public void Setting_the_same_value_again_does_not_notify()
        {
            var v = Sim.UniqueVar();
            int calls = 0;
            using (VariableManager.Subscribe(v, (n, x) => calls++))
            {
                VariableManager.Set(v, 5);
                VariableManager.Set(v, 5);
                VariableManager.Set(v, 5);
            }
            Assert.Equal(1, calls);
        }

        [Fact]
        public void Setting_a_never_set_variable_to_zero_still_notifies()
        {
            // Characterisation: an unset variable reads 0, but it is not "stored" until first Set, so Set(0) counts as a change.
            var v = Sim.UniqueVar();
            int calls = 0;
            using (VariableManager.Subscribe(v, (n, x) => calls++))
                VariableManager.Set(v, 0);
            Assert.Equal(1, calls);
        }

        [Fact]
        public void Dispose_stops_notifications_and_is_idempotent()
        {
            var v = Sim.UniqueVar();
            int calls = 0;
            var sub = VariableManager.Subscribe(v, (n, x) => calls++);
            VariableManager.Set(v, 1);
            sub.Dispose();
            sub.Dispose();
            VariableManager.Set(v, 2);
            Assert.Equal(1, calls);
        }

        [Fact]
        public void A_throwing_subscriber_does_not_stop_the_others_or_the_Set()
        {
            var v = Sim.UniqueVar();
            int good = 0;
            using (VariableManager.Subscribe(v, (n, x) => throw new InvalidOperationException("boom")))
            using (VariableManager.Subscribe(v, (n, x) => good++))
            {
                VariableManager.Set(v, 3);
            }
            Assert.Equal(3, VariableManager.Get(v));
            Assert.Equal(1, good);
        }

        [Fact]
        public void Multiple_subscribers_on_the_same_variable_all_fire_and_unsubscribe_independently()
        {
            var v = Sim.UniqueVar();
            int a = 0, b = 0;
            var subA = VariableManager.Subscribe(v, (n, x) => a++);
            var subB = VariableManager.Subscribe(v, (n, x) => b++);
            VariableManager.Set(v, 1);
            subA.Dispose();
            VariableManager.Set(v, 2);
            subB.Dispose();
            Assert.Equal(1, a);
            Assert.Equal(2, b);
        }

        [Fact]
        public void Variables_are_isolated_from_each_other()
        {
            var v1 = Sim.UniqueVar();
            var v2 = Sim.UniqueVar();
            int calls = 0;
            using (VariableManager.Subscribe(v1, (n, x) => calls++))
            {
                VariableManager.Set(v2, 9);
            }
            Assert.Equal(0, calls);
            Assert.Equal(0, VariableManager.Get(v1));
        }
    }
}
