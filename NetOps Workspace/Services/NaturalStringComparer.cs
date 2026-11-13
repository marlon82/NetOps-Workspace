using System;
using System.Collections.Generic;
using System.Globalization;

namespace ACLISessionManager.Wpf.Services
{
    /// <summary>
    /// Sorts embedded number sequences by their numeric value, so UV2 is placed
    /// before UV13 while the remaining text follows the current Windows culture.
    /// </summary>
    public sealed class NaturalStringComparer : IComparer<string>
    {
        public static NaturalStringComparer CurrentCultureIgnoreCase { get; } = new NaturalStringComparer();

        private NaturalStringComparer() { }

        public int Compare(string x, string y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x == null) return -1;
            if (y == null) return 1;

            var left = 0;
            var right = 0;
            while (left < x.Length && right < y.Length)
            {
                var leftIsDigit = char.IsDigit(x[left]);
                var rightIsDigit = char.IsDigit(y[right]);
                if (leftIsDigit && rightIsDigit)
                {
                    var leftEnd = left;
                    var rightEnd = right;
                    while (leftEnd < x.Length && char.IsDigit(x[leftEnd])) leftEnd++;
                    while (rightEnd < y.Length && char.IsDigit(y[rightEnd])) rightEnd++;

                    var leftSignificant = left;
                    var rightSignificant = right;
                    while (leftSignificant < leftEnd - 1 && x[leftSignificant] == '0') leftSignificant++;
                    while (rightSignificant < rightEnd - 1 && y[rightSignificant] == '0') rightSignificant++;

                    var leftLength = leftEnd - leftSignificant;
                    var rightLength = rightEnd - rightSignificant;
                    if (leftLength != rightLength) return leftLength.CompareTo(rightLength);

                    for (var index = 0; index < leftLength; index++)
                    {
                        var digitComparison = x[leftSignificant + index].CompareTo(y[rightSignificant + index]);
                        if (digitComparison != 0) return digitComparison;
                    }

                    var runLengthComparison = (leftEnd - left).CompareTo(rightEnd - right);
                    if (runLengthComparison != 0) return runLengthComparison;
                    left = leftEnd;
                    right = rightEnd;
                    continue;
                }

                var leftEndText = left;
                var rightEndText = right;
                while (leftEndText < x.Length && !char.IsDigit(x[leftEndText])) leftEndText++;
                while (rightEndText < y.Length && !char.IsDigit(y[rightEndText])) rightEndText++;
                var textComparison = CultureInfo.CurrentCulture.CompareInfo.Compare(
                    x, left, leftEndText - left,
                    y, right, rightEndText - right,
                    CompareOptions.IgnoreCase);
                if (textComparison != 0) return textComparison;
                left = leftEndText;
                right = rightEndText;
            }

            return (x.Length - left).CompareTo(y.Length - right);
        }
    }
}
