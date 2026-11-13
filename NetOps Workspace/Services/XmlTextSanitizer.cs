using System.Text;
using System.Xml;

namespace NetOps.Workspace.Services;

public static class XmlTextSanitizer
{
    public static string Sanitize(string value)
    {
        if (string.IsNullOrEmpty(value))
            return value ?? string.Empty;

        StringBuilder cleaned = null;
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            var validLength = 1;
            var isValid = XmlConvert.IsXmlChar(character);

            if (char.IsHighSurrogate(character)
                && index + 1 < value.Length
                && char.IsLowSurrogate(value[index + 1]))
            {
                validLength = 2;
                isValid = true;
            }

            if (isValid)
            {
                cleaned?.Append(value, index, validLength);
            }
            else
            {
                cleaned ??= new StringBuilder(value.Length).Append(value, 0, index);
            }

            index += validLength - 1;
        }

        return cleaned?.ToString() ?? value;
    }
}
