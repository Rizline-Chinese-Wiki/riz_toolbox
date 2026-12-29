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
        void Add(string id, params string[] dependencies)
        {
            var requires = dependencies.Select(x => new PluginDependency(x, new(1, 0))).ToArray();
            Require(f.Host.Register(new Plugin(id, _ => { }, requires)).Success && f.Host.Enable(id).Success, id);
        }
        Add(target);
        Add("root.right", target);
        Add("root.left", target);
        Add(shared, "root.right", "root.left"); // Both paths lead to the same dependent.
        Add(leaf, shared);
        Add("root.both", shared, target); // Its direct link takes precedence.
        Add("off.branch", target);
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
        }
        finally { f.Host.ActivationIntentsChanged -= OnWrite; }
        Console.WriteLine("PASS packaged manager impact preview, direct and indirect rows, diamond, paging, stale results and cancellation.");
    }
}
