// Copyright (c) DEMA Consulting
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using Avalonia.Automation;
using Avalonia.Controls;
using DemaConsulting.AgentControl.Settings;
using Material.Icons;
using Material.Icons.Avalonia;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     Fills a launch profile menu (the card's Launch drop-down, and the card's and the group header's
///     "Default launch profile" submenus) from a list of <see cref="LaunchProfileChoice"/> entries.
/// </summary>
/// <remarks>
///     The entries depend on the profiles that exist when the menu opens, so the view builds them in
///     code; this helper keeps that to one call per menu. Each entry's header is a <see cref="TextBlock"/>
///     so an underscore in a profile name is not taken as an access key; the current entry carries a check
///     mark; every entry has the given AutomationId and its label as its automation name. The implicit
///     default is set apart from the profiles by a separator. View code; UI thread only.
/// </remarks>
internal static class LaunchProfileMenus
{
    /// <summary>
    ///     Replaces a menu's entries with one entry per choice.
    /// </summary>
    /// <param name="items">The menu's (or submenu's) items.</param>
    /// <param name="choices">The entries, in order (see <see cref="LaunchProfileResolver"/>).</param>
    /// <param name="automationId">The AutomationId every entry gets.</param>
    /// <param name="chosen">What clicking an entry does.</param>
    /// <param name="isEnabled">Whether the entries can be clicked.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static void Fill(
        ItemCollection items,
        IReadOnlyList<LaunchProfileChoice> choices,
        string automationId,
        Action<LaunchProfileChoice> chosen,
        bool isEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(automationId);
        ArgumentNullException.ThrowIfNull(chosen);

        items.Clear();
        for (var index = 0; index < choices.Count; index++)
        {
            var choice = choices[index];
            var entry = new MenuItem
            {
                Header = new TextBlock { Text = choice.Label },
                Icon = choice.IsCurrent ? new MaterialIcon { Kind = MaterialIconKind.Check } : null,
                IsEnabled = isEnabled
            };
            AutomationProperties.SetAutomationId(entry, automationId);
            AutomationProperties.SetName(entry, choice.Label);
            ToolTip.SetTip(entry, choice.ToolTip);
            ToolTip.SetShowOnDisabled(entry, true);
            entry.Click += (_, _) => chosen(choice);
            items.Add(entry);

            // The profiles follow the implicit default, set apart from it
            if (choice.ProfileId == LaunchProfileRules.DefaultProfileId && index < choices.Count - 1)
            {
                items.Add(new Separator());
            }
        }
    }
}
