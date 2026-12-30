using System.Text.RegularExpressions;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.ParserTests
{
    [TestFixture]
    public class RegexReplaceFixture : CoreTest
    {
        [Test]
        public void should_return_pattern_from_to_string()
        {
            var replace = new RegexReplace(@"\[(?:ettv|rartv)\]$", string.Empty, RegexOptions.IgnoreCase);

            replace.ToString().Should().Be(@"\[(?:ettv|rartv)\]$");
        }

        [Test]
        public void should_return_pattern_from_to_string_when_using_match_evaluator()
        {
            var replace = new RegexReplace(@"(\d+)", m => m.Value, RegexOptions.None);

            replace.ToString().Should().Be(@"(\d+)");
        }
    }
}
