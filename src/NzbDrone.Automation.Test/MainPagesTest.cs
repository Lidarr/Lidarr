using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Automation.Test.PageModel;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Support.UI;

namespace NzbDrone.Automation.Test
{
    [TestFixture]
    public class MainPagesTest : AutomationTest
    {
        private PageBase _page;

        [SetUp]
        public void Setup()
        {
            _page = new PageBase(driver);
        }

        [Test]
        public void artist_page()
        {
            _page.LibraryNavIcon.Click();
            _page.WaitForNoSpinner();

            var imageName = MethodBase.GetCurrentMethod().Name;
            TakeScreenshot(imageName);

            _page.Find(By.CssSelector("div[class*='ArtistIndex']")).Should().NotBeNull();
        }

        [Test]
        public void calendar_page()
        {
            _page.CalendarNavIcon.Click();
            _page.WaitForNoSpinner();

            var imageName = MethodBase.GetCurrentMethod().Name;
            TakeScreenshot(imageName);

            _page.Find(By.CssSelector("div[class*='CalendarPage']")).Should().NotBeNull();
        }

        [Test]
        public void activity_page()
        {
            _page.ActivityNavIcon.Click();
            _page.WaitForNoSpinner();

            var imageName = MethodBase.GetCurrentMethod().Name;
            TakeScreenshot(imageName);

            _page.Find(By.LinkText("Queue")).Should().NotBeNull();
            _page.Find(By.LinkText("History")).Should().NotBeNull();
            _page.Find(By.LinkText("Blocklist")).Should().NotBeNull();
        }

        [Test]
        public void wanted_page()
        {
            _page.WantedNavIcon.Click();
            _page.WaitForNoSpinner();

            _page.Find(By.LinkText("Missing")).Should().NotBeNull();
            _page.Find(By.LinkText("Cutoff Unmet")).Should().NotBeNull();
        }

        [Test]
        public void missing_toolbar_keeps_manual_import_accessible_across_viewport_sizes()
        {
            var originalTab = driver.CurrentWindowHandle;
            var missingUrl = new Uri(new Uri(driver.Url), "/wanted/missing");
            var wait = new WebDriverWait(driver, TimeSpan.FromSeconds(5));
            driver.ExecuteScript("window.open('about:blank', '_blank');");
            driver.SwitchTo().Window(wait.Until(d => d.WindowHandles.SingleOrDefault(h => h != originalTab)));

            var chrome = (ChromeDriver)driver;
            try
            {
                // Emulate a phone viewport even when Chrome enforces a wider minimum window.
                chrome.ExecuteChromeCommand("Emulation.setDeviceMetricsOverride", new Dictionary<string, object>
                {
                    ["width"] = 360,
                    ["height"] = 720,
                    ["deviceScaleFactor"] = 1,
                    ["mobile"] = false
                });

                driver.Navigate().GoToUrl(missingUrl);
                var toolbar = _page.Find(By.CssSelector("[class*='Missing-toolbar']"));
                var manualImport = By.XPath(".//button[normalize-space(.)='Manual Import']");
                var more = By.CssSelector("button[aria-controls][aria-expanded]");
                var trigger = wait.Until(_ => toolbar.FindElement(more));
                toolbar.FindElements(manualImport).Should().BeEmpty();
                toolbar.FindElements(By.TagName("button")).Select(b => b.Location.Y).Distinct().Should().ContainSingle();

                trigger.Click();
                var menu = _page.Find(By.Id(trigger.GetAttribute("aria-controls")));
                wait.Until(_ => menu.FindElement(manualImport).Displayed);
                menu.FindElement(manualImport).Enabled.Should().BeTrue();

                chrome.ExecuteChromeCommand("Emulation.clearDeviceMetricsOverride", new Dictionary<string, object>());
                wait.Until(_ => toolbar.FindElement(manualImport).Displayed);
                toolbar.FindElements(more).Should().BeEmpty();
            }
            finally
            {
                driver.Close();
                driver.SwitchTo().Window(originalTab);
            }
        }

        [Test]
        public void system_page()
        {
            _page.SystemNavIcon.Click();
            _page.WaitForNoSpinner();

            var imageName = MethodBase.GetCurrentMethod().Name;
            TakeScreenshot(imageName);

            _page.Find(By.CssSelector("div[class*='Health']")).Should().NotBeNull();
        }

        [Test]
        public void add_artist_page()
        {
            _page.LibraryNavIcon.Click();
            _page.WaitForNoSpinner();
            _page.Find(By.LinkText("Add New")).Click();
            _page.WaitForNoSpinner();

            var imageName = MethodBase.GetCurrentMethod().Name;
            TakeScreenshot(imageName);

            _page.Find(By.CssSelector("input[class*='AddNewItem-searchInput']")).Should().NotBeNull();
        }
    }
}
