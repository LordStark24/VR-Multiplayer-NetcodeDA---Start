using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;

public static class LeaderboardFormatting
{
    public static void AppendRow(
        StringBuilder output,
        TMP_Text text,
        string player,
        string level,
        string damage,
        string kills,
        string deaths)
    {
        float width = Mathf.Max(
            1f,
            text.rectTransform.rect.width -
            text.margin.x - text.margin.z);

        output.Append("<pos=0>");
        output.Append(player);

        AppendCentered(output, text, level, width * 0.36f);
        AppendCentered(output, text, damage, width * 0.52f);
        AppendCentered(output, text, kills, width * 0.71f);
        AppendCentered(output, text, deaths, width * 0.89f);

        output.AppendLine();
    }

    private static void AppendCentered(
        StringBuilder output,
        TMP_Text text,
        string value,
        float center)
    {
        float valueWidth = text.GetPreferredValues(value).x;
        float left = center - valueWidth * 0.5f;

        output.Append("<pos=");
        output.Append(left.ToString("0.##", CultureInfo.InvariantCulture));
        output.Append(">");
        output.Append(value);
    }
}