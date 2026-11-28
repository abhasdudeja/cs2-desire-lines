"""The store listing (src/CS2Od/Properties/PublishConfiguration.xml) and the publish profiles follow the official CS2 mod template (the toolchain's ColossalOrder.ModTemplate package)."""
import re
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROPS = ROOT / "src" / "CS2Od" / "Properties"


class PublishConfigTest(unittest.TestCase):
    def setUp(self):
        self.tree = ET.parse(PROPS / "PublishConfiguration.xml").getroot()
        self.raw = (PROPS / "PublishConfiguration.xml").read_text(encoding="utf-8")

    def value(self, tag):
        e = self.tree.find(tag)
        self.assertIsNotNone(e, tag)
        return e.get("Value")

    def test_the_elements_of_the_official_template_are_present(self):
        for tag in ("ModId", "DisplayName", "ShortDescription", "LongDescription", "Thumbnail", "Screenshot", "Tag", "ForumLink", "ModVersion", "GameVersion", "Dependency", "RequiredDLC", "ChangeLog", "ExternalLink"):
            self.assertIsNotNone(self.tree.find(tag), tag)

    def test_the_listing_values(self):
        self.assertEqual(self.value("DisplayName"), "Desire Lines")
        self.assertEqual(self.value("ModId"), "", "empty until the first upload; paste the id the publisher prints, then use NewVersion / Update")
        self.assertRegex(self.value("ModVersion"), r"^\d+\.\d+(\.\d+)?$")
        self.assertRegex(self.value("GameVersion"), r"^\d+\.\d+\.(\*|\d+)")
        short = self.value("ShortDescription")
        self.assertTrue(40 <= len(short) <= 250, len(short))

    def test_the_multi_line_fields_have_no_indentation(self):
        # the toolchain page: "You must ensure there are no spaces at the beginning of the multi-line entries"
        for tag in ("LongDescription", "ChangeLog"):
            text = self.tree.find(tag).text
            self.assertTrue(text and text.strip(), tag)
            for line in text.splitlines():
                if line.strip():  # the tab before the closing tag is the template's own indentation of the tag, not of a text line
                    self.assertFalse(line[:1] in (" ", "\t"), f"{tag}: indented line {line!r}")

    def test_the_long_description_uses_only_the_markdown_subset(self):
        text = self.tree.find("LongDescription").text
        for line in text.splitlines():
            if line.strip():
                self.assertTrue(re.match(r"^(#{1,3} |\* |\*\*|[A-Za-z0-9])", line), f"unexpected markup: {line!r}")
        self.assertNotIn("```", text)
        self.assertNotIn("](", text, "no links or images in the long description")

    def test_the_images_exist(self):
        files = [self.value("Thumbnail")] + [e.get("Value") for e in self.tree.findall("Screenshot") if e.get("Value")]
        self.assertGreaterEqual(len(files), 3)
        for f in files:
            self.assertTrue((PROPS.parent / f).exists(), f)

    def test_each_image_is_under_the_publisher_size_limit(self):
        # ModPublisher refuses an image over 2.1 MB ("Image size should not exceed 2.1 MB", seen 2026-11-28); keep a margin
        files = [self.value("Thumbnail")] + [e.get("Value") for e in self.tree.findall("Screenshot") if e.get("Value")]
        for f in files:
            size = (PROPS.parent / f).stat().st_size
            self.assertLess(size, 2_000_000, f"{f} is {size} bytes")

    def test_the_three_publish_profiles_map_to_the_publisher_commands(self):
        want = {"PublishNewMod.pubxml": "Publish", "PublishNewVersion.pubxml": "NewVersion", "UpdatePublishedConfiguration.pubxml": "Update"}
        for name, cmd in want.items():
            text = (PROPS / "PublishProfiles" / name).read_text(encoding="utf-8")
            self.assertIn(f"<ModPublisherCommand>{cmd}</ModPublisherCommand>", text, name)
            self.assertIn("<TargetFramework>net48</TargetFramework>", text)

    def test_the_csproj_points_at_the_listing_and_imports_the_toolchain(self):
        proj = (ROOT / "src" / "CS2Od" / "CS2Od.csproj").read_text(encoding="utf-8")
        self.assertIn("<PublishConfigurationPath>Properties\PublishConfiguration.xml</PublishConfigurationPath>", proj)
        self.assertIn("Mod.props", proj)
        self.assertIn("Mod.targets", proj)


if __name__ == "__main__":
    unittest.main()
