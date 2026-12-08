namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// Building blocks for pages written in code, drawn from the shared styles so they follow
/// the app's look in light and dark themes.
/// </summary>
internal static class PageParts
{
	public static Style? Style(string key) =>
		Application.Current != null && Application.Current.Resources.TryGetValue(key, out var value)
			? value as Style
			: null;

	public static Label Title(string text) => new() { Text = text, Style = Style("SectionTitle") };

	public static Label Caption(string text) => new() { Text = text, Style = Style("Caption") };

	public static Border Card(params IView[] children)
	{
		var stack = new VerticalStackLayout { Spacing = 10 };
		foreach (var child in children)
			stack.Add(child);
		return new Border { Style = Style("Card"), Content = stack };
	}

	/// <summary>A label on the left with its figure on the right.</summary>
	public static Grid Row(string label, string value, bool bold = false, Color? valueColor = null)
	{
		var grid = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			ColumnSpacing = 12
		};
		grid.Add(new Label
		{
			Text = label,
			FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
			LineBreakMode = LineBreakMode.WordWrap
		});
		var figure = new Label
		{
			Text = value,
			FontAttributes = FontAttributes.Bold,
			HorizontalTextAlignment = TextAlignment.End
		};
		if (valueColor != null)
			figure.TextColor = valueColor;
		grid.Add(figure, 1);
		return grid;
	}
}
