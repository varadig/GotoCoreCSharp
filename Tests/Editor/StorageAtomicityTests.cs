using System;
using System.IO;
using System.Reflection;
using GotoCore.Storage;
using NUnit.Framework;

namespace GotoCore.Tests
{
    public class StorageAtomicityTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "gotocore-atomic-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Test]
        public void ReplaceFile_WhenSourceIsMissing_KeepsExistingDestination()
        {
            var destination = Path.Combine(_dir, "save.json");
            File.WriteAllText(destination, "old");
            var replace = typeof(FileStorage).GetMethod("ReplaceFile", BindingFlags.NonPublic | BindingFlags.Static);

            Assert.Catch(() => replace.Invoke(null, new object[] { Path.Combine(_dir, "missing.tmp"), destination }));

            Assert.AreEqual("old", File.ReadAllText(destination));
        }

        [Test]
        public void WriteText_ReplacesContentAndLeavesNoTempFiles()
        {
            var storage = new FileStorage(_dir);
            storage.WriteText("save.json", "one");
            storage.WriteText("save.json", "two");

            Assert.AreEqual("two", storage.ReadText("save.json"));
            Assert.AreEqual(0, Directory.GetFiles(_dir, "*.tmp").Length);
        }
    }
}
