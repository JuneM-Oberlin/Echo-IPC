using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace Echo.Windows;

public sealed class MainWindow : Window
{
	private readonly IReadOnlyList<(MainTab Tab, string Label, Action Draw)> _tabs;

	private readonly Action<MainTab>? _tabOpened;

	private MainTab? _pendingTab;

	private MainTab? _activeTab;

	public MainWindow(IReadOnlyList<(MainTab Tab, string Label, Action Draw)> tabs, Action<MainTab>? tabOpened = null)
		: base("Echo v0.8.1###EchoSettings")
	{
		_tabs = tabs;
		_tabOpened = tabOpened;
		base.Size = new Vector2(560f, 440f);
		base.SizeCondition = ImGuiCond.FirstUseEver;
		base.SizeConstraints = new WindowSizeConstraints
		{
			MinimumSize = new Vector2(560f, 440f),
			MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
		};
		base.Flags = ImGuiWindowFlags.HorizontalScrollbar;
	}

	public void OpenTab(MainTab tab)
	{
		_pendingTab = tab;
		base.IsOpen = true;
	}

	public override void Draw()
	{
		if (!ImGui.BeginTabBar("##echoTabs"))
		{
			return;
		}
		foreach (var tab in _tabs)
		{
			MainTab item = tab.Tab;
			string item2 = tab.Label;
			Action item3 = tab.Draw;
			ImGuiTabItemFlags flags = ((_pendingTab == item) ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None);
			if (ImGui.BeginTabItem(item2, flags))
			{
				if (_activeTab != item)
				{
					_activeTab = item;
					_tabOpened?.Invoke(item);
				}
				if (_pendingTab == item)
				{
					_pendingTab = null;
				}
				item3();
				ImGui.EndTabItem();
			}
		}
		ImGui.EndTabBar();
	}
}
