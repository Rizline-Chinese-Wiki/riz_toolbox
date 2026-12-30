using RizToolbox.Core;
using RizToolbox.Sdk;

internal static class ManagerImpactChecks
{
    // Use the same loaded Creator package, settings button, host and confirmation pump as the other manager checks.
    internal static void Run(Fixture f, Action open, Func<string, FakeGameChoice> visible, Action<string, int?, bool> answer)
    {
        const string target = "demo.source", impact = "停用影响";
        const string shared = "join.parallel.observer-01.common-end", leaf = "join.parallel.observer-02.common-end";
        void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message + " | " + f.Backend.Choice?.ReadPrompt());
        }
        Plugin Dependent(string id, params string[] dependencies) =>
            new(id, _ => { }, dependencies.Select(x => new PluginDependency(x, new(1, 0))).ToArray());
        Plugin Add(string id, params string[] dependencies)
        {
            var plugin = Dependent(id, dependencies);
            Require(f.Host.Register(plugin).Success && f.Host.Enable(id).Success, id);
            return plugin;
        }
        Add(target);
        Add("root.right", target);
        Add("root.left", target);
        Add(shared, "root.right", "root.left"); // Both paths lead to the same dependent.
        Add(leaf, shared);
        Add("root.both", shared, target); // Its direct link takes precedence.
        var branch = Add("off.branch", target);
        Add("off.wait", "off.branch", target);
        Require(f.Host.Disable("off.branch").Success &&
            f.Host.Statuses.Single(x => x.Id == "off.wait").State == PluginState.Waiting, "Missing waiting dependent");

        string[] Items(string title) => visible(title).ReadPrompt().Message.Split('\n');
        void Pick(string title, string label)
        {
            var index = Array.FindIndex(Items(title), row => row == label || row.EndsWith("  " + label, StringComparison.Ordinal));
            Require(index >= 0, "Missing action or row " + label);
            answer(title, index, false);
        }
        void Back(string title) => answer(title, null, true);
        void Preview()
        {
            Require(visible("已安装").ReadPrompt().Title.Contains("2/"), "Lost the selected installation page");
            Pick("已安装", target);
            Pick(target, impact);
        }
        void FirstPage()
        {
            var title = visible(impact).ReadPrompt().Title;
            Require(title.Contains("运行中") && title.Contains("直接 3") && title.Contains("间接 2") && title.EndsWith("1/2") &&
                Items(impact).SequenceEqual(new[] { "直接    root.both", "直接    root.left", "直接    root.right", "下一页" }),
                "Direct, indirect or inactive dependent counted incorrectly");
        }
        void Changed()
        {
            Require(visible(impact).ReadPrompt().Message.Contains("已变化"), "Stale impact rows were accepted");
            answer(impact, null, false);
        }
        var before = f.Host.CaptureActivationIntents();
        int writes = 0;
        void OnWrite() => writes++;
        void Diagnostics()
        {
            const string about = "关于与诊断", issues = "异常与等待", detail = "模组详情";
            const string consent = "确认启用模组", inspect = "查看依赖与状态";
            const string internalMessage = "private-fixture-detail";
            var replace = typeof(PluginHost).GetMethod("ReplaceDisabled",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .CreateDelegate<Func<string, IRizPlugin, IRizPlugin, OperationResult>>(f.Host);
            void Manage(string id, string provider)
            {
                int start = writes;
                Pick(issues, id);
                Require(visible(detail).ReadPrompt().Message.Contains("确认管理 " + provider + "。"), "Wrong recovery for " + id);
                answer(detail, null, false);
                visible(provider + " · ");
                Require(writes == start, "Opening actions changed activation for " + id);
            }
            void Request(string id, string action, bool cancel = false)
            {
                int start = writes;
                Pick(id, action);
                var prompt = visible(consent).ReadPrompt();
                Require(writes == start && prompt.Id == "activation-confirm" && prompt.Message.StartsWith(id + "  v1.0") &&
                    prompt.Message.Contains("riz.mod-manager"), "Expected host consent for " + id);
                answer(consent, null, cancel);
                if (!cancel)
                {
                    Require(visible("模组管理").ReadPrompt().Message.Contains("已启用") &&
                        f.Host.Statuses.Single(x => x.Id == id).State == PluginState.Enabled, "Failed to recover " + id);
                    answer("模组管理", null, false);
                }
                Require(writes == start + (cancel ? 0 : 1), "Unexpected activation count for " + id);
            }
            // Reuse the six waiting dependents left by the confirmed stop above.
            bool fail = true;
            foreach (var id in new[] { "z.fault", "z.alpha", "z.retired" })
            {
                Require(f.Host.Register(new Plugin(id, _ =>
                {
                    if (fail) throw new InvalidOperationException(internalMessage);
                })).Success, id);
                Require(f.Host.Enable(id).Error is { Code: ErrorCode.InternalError, Message: internalMessage },
                    "Expected a real activation failure");
            }
            Require(f.Host.Disable("z.retired").Success &&
                f.Host.Statuses.Single(x => x.Id == "z.retired").State == PluginState.Faulted,
                "Expected a fault retained after explicit disable");
            var initialWrites = writes;
            open();
            Pick("模组", about);
            var summary = visible(about).ReadPrompt().Message;
            Require(summary.Contains("等待 6") && summary.Contains("异常 2") && summary.Contains("确认查看") &&
                !summary.Contains(internalMessage), "Incorrect diagnostics summary");
            Back(about);
            Pick("模组", about);
            answer(about, null, false);
            var first = Items(issues);
            Require(visible(issues).ReadPrompt().Title.EndsWith("1/3") && first.Length == 4 &&
                first[0] == "异常  z.alpha" && first[1] == "异常  z.fault" && first[2].StartsWith("等待中  "),
                "Expected only active faults before waiting mods, sorted by ID");
            Pick(issues, "z.alpha");
            var fault = visible(detail).ReadPrompt().Message;
            Require(fault.Contains("z.alpha") && fault.Contains("v1.0") && fault.Contains("异常") &&
                fault.Contains("InternalError") && fault.Contains("重试启用") && fault.Contains("确认管理 z.alpha。") &&
                !fault.Contains(internalMessage),
                "Fault details must give safe recovery advice");
            answer(detail, null, false);
            Require(Items("z.alpha · 异常").SequenceEqual(new[] { "停用", inspect, "重试启用" }), "Missing fault actions");
            Back("z.alpha");
            Pick(issues, "下一页");
            var second = Items(issues);
            Require(second.SequenceEqual(new[] { "等待中  off.wait", "等待中  replacement", "等待中  root.both", "下一页" }),
                "Wrong waiting group or page");
            Pick(issues, "off.wait");
            Require(visible(detail).ReadPrompt().Message.Contains("必需依赖 off.branch 已停用"), "Missing direct dependency reason");
            Back(detail);
            Require(Items(issues).SequenceEqual(second), "Closing details lost the selected diagnostics page");
            // Both off.branch and demo.source are disabled. Respect declared order, not sorted ID order.
            Manage("off.wait", "off.branch");
            Require(Items("off.branch · 已停用").SequenceEqual(new[] { "启用", inspect }), "Wrong disabled provider menu");
            Back("off.branch");
            Require(Items(issues).SequenceEqual(second), "Closing actions lost the selected diagnostics page");
            Manage("off.wait", "off.branch");
            Pick("off.branch", inspect);
            var dependency = visible(detail).ReadPrompt().Message;
            Require(dependency.StartsWith("off.branch ") && dependency.Contains(target) && !dependency.Contains("确认管理"),
                "Inspect must show the provider's own dependencies without another shortcut");
            answer(detail, null, false);
            Manage("off.wait", "off.branch");
            Request("off.branch", "启用", cancel: true);
            Require(Items(issues).SequenceEqual(second) && writes == initialWrites, "Cancel changed activation or lost the page");

            Pick(issues, "off.wait");
            Require(replace("off.branch", branch, Dependent("off.branch", target)).Success, "Cannot reload disabled provider");
            answer(detail, null, false);
            Require(visible(issues).ReadPrompt().Message.Contains("状态已变化"), "Opened a same-ID replacement provider");
            Back(issues);
            Require(Items(issues).SequenceEqual(second), "Stale provider did not return to the same page");
            Pick(issues, "下一页");
            Require(Items(issues).SequenceEqual(new[] { "等待中  root.left", "等待中  root.right", "回到第一页" }),
                "Unexpected entries on the final diagnostics page");
            Pick(issues, "回到第一页");
            Require(Items(issues).SequenceEqual(first) && writes == initialWrites, "Diagnosis changed the list or activation");

            fail = false;
            Require(f.Host.Enable("z.alpha").Success, "Cannot recover fault");
            Pick(issues, "z.alpha");
            Require(visible(issues).ReadPrompt().Message.Contains("状态已变化"), "Opened a stale fault");
            Back(issues);
            Require(Items(issues)[0] == "异常  z.fault", "Recovered fault persisted after refresh");
            Manage("z.fault", "z.fault");
            Request("z.fault", "重试启用");
            Back(issues);
            Require(f.Host.Enable(target).Success, "Cannot restore dependencies");
            answer(about, null, false);
            Require(Items(issues).Single() == "等待中  off.wait", "Expected only the last waiting dependent");
            Require(f.Host.Enable("off.branch").Success, "Cannot restore the final dependency");
            Pick(issues, "off.wait");
            var healthy = visible(about).ReadPrompt().Message;
            Require(healthy.Contains("等待 0") && healthy.Contains("异常 0") && !healthy.Contains("确认查看"),
                "Last recovered row did not return to a healthy summary");
            answer(about, null, false);
            Pick("模组", about);
            Back(about);
            Back("模组");
            Require(writes == initialWrites + 4, "Only the four explicit recoveries should change activation");

            Require(f.Host.Disable("off.branch").Success, "Cannot disable provider for recovery");
            open();
            Pick("模组", about);
            answer(about, null, false);
            Manage("off.wait", "off.branch");
            Request("off.branch", "启用");
            Require(f.Host.Statuses.Single(x => x.Id == "off.wait").State == PluginState.Enabled &&
                !visible(about).ReadPrompt().Message.Contains("确认查看"), "The last dependent did not recover");
            Back(about);
            Back("模组");

            fail = true;
            Require(f.Host.Enable("z.retired").Error?.Code == ErrorCode.InternalError, "Expected a faulted provider");
            // A later faulted dependency must not hide an earlier missing or waiting one.
            Plugin Missing() => Dependent("z.missing", "z.absent", "z.retired");
            var missing = Missing();
            var blocked = new[] { missing, Dependent("z.failed", "z.retired"), Dependent("z.waiting", "z.missing", "z.retired") };
            foreach (var mod in blocked)
                Require(f.Host.Register(mod).Success && f.Host.Enable(mod.Manifest.Id).Error?.Code == ErrorCode.DependencyUnsatisfied,
                    "Expected a blocked dependent " + mod.Manifest.Id);
            var beforeSwap = writes;
            open();
            Pick("模组", about);
            answer(about, null, false);
            void Reason(string id, string reason, bool actionable = false)
            {
                Pick(issues, id);
                var message = visible(detail).ReadPrompt().Message;
                Require(message.Contains("必需依赖 " + reason) && !message.Contains(internalMessage) &&
                    message.Contains("确认管理") == actionable, "Wrong direct cause or action for " + id);
                if (actionable) Back(detail);
                else answer(detail, null, false);
                visible(issues);
            }
            Reason("z.failed", "z.retired 异常", actionable: true);
            Reason("z.waiting", "z.missing 等待中");

            // Use the loader's guarded swap for fixture setup. Only the instance changes in the displayed row.
            Require(f.Host.Disable("z.missing").Success && replace("z.missing", missing, Missing()).Success &&
                f.Host.Enable("z.missing").Error?.Code == ErrorCode.DependencyUnsatisfied, "Cannot replace the waiting fixture");
            Pick(issues, "z.missing");
            Require(visible(issues).ReadPrompt().Message.Contains("状态已变化"), "Old row opened a same-ID replacement");
            answer(issues, null, false);
            Reason("z.missing", "z.absent 未注册");
            Manage("z.failed", "z.retired");
            Require(writes == beforeSwap + 2, "Inspecting blockers changed activation");
            // The provider itself is unchanged, but the original issue no longer exists.
            Require(f.Host.Disable("z.failed").Success, "Cannot retire the blocked dependent");
            Pick("z.retired", "重试启用");
            Require(visible(issues).ReadPrompt().Message.Contains("状态已变化") && writes == beforeSwap + 3,
                "A stale issue requested changes to its provider");
            answer(issues, null, false);
            Manage("z.retired", "z.retired");
            Pick("z.retired", "停用");
            Require(visible("确认停用模组").ReadPrompt().Message.StartsWith("z.retired  v1.0") &&
                writes == beforeSwap + 3, "Disabling a fault must still require consent");
            answer("确认停用模组", null, false);
            Require(visible("模组管理").ReadPrompt().Message == "z.retired\n已停用" &&
                f.Host.Statuses.Single(x => x.Id == "z.retired").State == PluginState.Faulted &&
                writes == beforeSwap + 4, "A retained error hid the confirmed stop");
            answer("模组管理", null, false);
            Require(!Items(issues).Any(x => x.EndsWith("  z.retired", StringComparison.Ordinal)),
                "An explicitly stopped fault still appeared in active issues");
            Back(issues);
            Back(about);
            Back("模组");
            foreach (var mod in blocked.Where(m => m.Manifest.Id != "z.failed"))
                Require(f.Host.Disable(mod.Manifest.Id).Success, mod.Manifest.Id);
            open();
            Pick("模组", "已安装");
            while (Items("已安装").Contains("下一页") && !Items("已安装").Contains("已停用  z.retired"))
                Pick("已安装", "下一页");
            Pick("已安装", "已停用  z.retired");
            Require(Items("z.retired · 已停用").SequenceEqual(new[] { "启用", inspect }),
                "Stopped provider still offers a retry or a redundant stop");
            Pick("z.retired", inspect);
            var retained = visible(detail).ReadPrompt().Message;
            Require(retained.Contains("已停用") && retained.Contains("InternalError") && !retained.Contains(internalMessage),
                "Keep the failure code in details for a stopped mod");
            answer(detail, null, false);
            Back("已安装");
            Back("模组");

            // A stopped dependency hides a cycle from the host until someone tries enabling it.
            Require(f.Host.Register(Dependent("cycle.first", "cycle.second")).Success &&
                f.Host.Register(Dependent("cycle.second", "cycle.first")).Success &&
                f.Host.Disable("cycle.second").Success &&
                f.Host.Enable("cycle.first").Error?.Code == ErrorCode.DependencyUnsatisfied,
                "Expected a hidden required dependency cycle");
            int beforeCycle = writes;
            open();
            Pick("模组", about);
            answer(about, null, false);
            Pick(issues, "cycle.first");
            var cycle = visible(detail).ReadPrompt().Message;
            Require(cycle.Contains("循环") && !cycle.Contains("确认管理"), "A dependency cycle offered an activation shortcut");
            answer(detail, null, false);
            Back(issues);
            Back(about);
            Back("模组");
            Require(writes == beforeCycle, "Inspecting a cycle changed activation");
            Require(f.Host.Disable("cycle.first").Success, "Cannot clear cycle fixture");
        }
        f.Host.ActivationIntentsChanged += OnWrite;
        try
        {
            open();
            Pick("模组", "已安装");
            Pick("已安装", "b");
            Require(Items("b").SequenceEqual(new[] { "停用", "查看依赖与状态", "模组设置", impact }), "Settings displaced by preview");
            Pick("b", impact);
            Require(visible(impact).ReadPrompt().Message.Contains("没有运行中的模组"), "Expected an empty preview");
            answer(impact, null, false);
            Pick("已安装", "下一页");
            Preview();
            FirstPage();
            Pick(impact, "root.both");
            var direct = visible("依赖详情").ReadPrompt().Message;
            Require(direct.Contains("root.both") && direct.Contains("直接依赖") && direct.Contains(target), "Wrong direct detail");
            Back("依赖详情");
            FirstPage();
            Pick(impact, "下一页");
            var rows = Items(impact);
            Require(rows.Length == 3 && rows[0] != rows[1] && rows.Take(2).All(x => x.StartsWith("间接")) &&
                rows[2] == "回到第一页", "Long IDs were indistinguishable or a diamond was counted twice");
            foreach (var (index, id) in new[] { (0, shared), (1, leaf) })
            {
                answer(impact, index, false);
                var detail = visible("依赖详情").ReadPrompt().Message;
                Require(detail.StartsWith(id, StringComparison.Ordinal) && detail.Contains("间接依赖") && detail.Contains(target) &&
                    (index == 0 || detail.Contains(shared)), "Missing full dependent ID or link");
                answer("依赖详情", null, index == 0);
                Require(Items(impact).SequenceEqual(rows), "Wrong page after closing details");
            }
            Pick(impact, "回到第一页");
            FirstPage();
            Back(impact);
            Pick("已安装", target);
            Pick(target, "停用");
            var consent = visible("确认停用模组").ReadPrompt();
            Require(consent.Id == "activation-confirm" && consent.Message.Contains(target) && consent.Message.Contains("riz.mod-manager"),
                "The host must still ask the player");
            Back("确认停用模组");
            Require(writes == 0 && before.SequenceEqual(f.Host.CaptureActivationIntents()), "Preview or cancellation changed activation");

            // Change the live graph outside the UI while a page, a row and a detail are open.
            Preview();
            Require(f.Host.Disable(leaf).Success, "Cannot retire the last dependent");
            Pick(impact, "下一页");
            Changed();
            Preview();
            Require(Items(impact).Length == 4 && visible(impact).ReadPrompt().Title.Contains("间接 1"), "Stale leaf after refresh");
            Require(f.Host.Enable(leaf).Success, "Cannot restore the last dependent");
            Pick(impact, "root.left");
            Changed();
            Preview();
            FirstPage();
            Pick(impact, "下一页");
            answer(impact, 1, false);
            Require(f.Host.Disable(leaf).Success, "Cannot change an inspected dependent");
            Add("replacement", shared); // Same totals, different member.
            Back("依赖详情");
            Changed();
            Preview();
            FirstPage();
            Pick(impact, "下一页");
            Pick(impact, "replacement");
            Require(visible("依赖详情").ReadPrompt().Message.Contains(shared), "Missing the replacement's direct provider");
            Back("依赖详情");
            Back(impact);
            Pick("已安装", target);
            Pick(target, "停用");
            Require(writes == 4 && f.Host.Statuses.Single(x => x.Id == target).State == PluginState.Enabled,
                "Only explicit fixture changes should reach the host before confirmation");
            var running = f.Host.Statuses.Where(x => x.State == PluginState.Enabled).Select(x => x.Id).ToHashSet();
            answer("确认停用模组", null, false);
            running.ExceptWith(f.Host.Statuses.Where(x => x.State == PluginState.Enabled).Select(x => x.Id));
            Require(writes == 5 && running.SetEquals(new[] { target, "root.both", "root.left", "root.right", shared, "replacement" }),
                "The host stopped a different set of mods than the preview");
            answer("模组管理", null, false);
            Pick("已安装", "下一页");
            foreach (var id in new[] { "off.branch", "off.wait" })
            {
                Pick("已安装", id);
                Require(!Items(id).Contains(impact), "Inactive mod offered a running impact preview");
                Back(id);
            }
            Back("已安装");
            Back("模组");
            Require(writes == 5, "Inspecting an inactive mod changed activation");
            Diagnostics();
        }
        finally { f.Host.ActivationIntentsChanged -= OnWrite; }
        Console.WriteLine("PASS packaged manager impact preview, direct and indirect rows, diamond, paging, stale results and cancellation.");
        Console.WriteLine("PASS packaged manager diagnostics, blocker navigation, stale actions, cancellation and confirmed recovery.");
    }
}
