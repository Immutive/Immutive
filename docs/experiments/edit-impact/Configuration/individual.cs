            // The same ordinary source declarations. Select via the optional generated API.
            if (path is not ("Pool.Minimum" or "Pool.Capacity")) return false;
            if (Read(minimum) is not int min || Read(pool.Capacity) is not int cap) return false;
            string inputName = path == "Pool.Minimum" ? nameof(Budget.Minimum) : nameof(Budget.Capacity);
            var input = new Budget.Input(min, cap, Total);
            var declared = Budget.Rules;
            int touched = 0, mask = 0;
            bool passes = true;
            if (declared.Count != 5) return false;
            for (int i = 0; i < declared.Count; ++i)
            {
                var rule = declared[i];
                if (!rule.Members.Contains(inputName)) continue;
                mask |= 1 << i;
                ++touched;
                passes &= rule.IsSatisfied(input) == true;
            }
            if (touched == 0 || mask != global::Probe.Rules.Mask(path))
                throw new InvalidOperationException("Mismatch between #543 and the editor projection");
            if (passes) return Hit(now, touched);
            global::Probe.Impact.Count("configuration.rules-extra", touched);
