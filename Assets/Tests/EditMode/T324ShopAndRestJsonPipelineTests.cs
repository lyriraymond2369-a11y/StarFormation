using System.IO;
using NUnit.Framework;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T324ShopAndRestJsonPipelineTests
    {
        private static readonly string SampleRoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        [Test]
        public void T324_01_LoadFromDirectory_LoadsAllSevenRoomTypesIncludingShopAndRest()
        {
            Assert.IsTrue(Directory.Exists(SampleRoomsDirectory), $"Rooms directory not found: {SampleRoomsDirectory}");
            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory, "*.json", recursive: true);

            Assert.GreaterOrEqual(db.Count, 7, "Expected at least 7 room JSON files across Battle/Elite/Boss/Event/Reward/Shop/Rest.");
            Assert.IsTrue(db.TryGetRoom("ROOM_SHP_星尘补给市集", out RoomDefinition shopRoom));
            Assert.AreEqual(MapNodeType.Shop, shopRoom.NodeType);
            Assert.IsNotNull(shopRoom.ShopPayload);
            Assert.AreEqual(3, shopRoom.ShopPayload.Offers.Count);
            Assert.AreEqual(3, shopRoom.ShopPayload.RelicSlotCount);
            Assert.AreEqual(25, shopRoom.ShopPayload.RefreshCost);
            Assert.IsNotNull(shopRoom.ShopPayload.DialogueTree);

            Assert.IsTrue(db.TryGetRoom("ROOM_RST_星火营地", out RoomDefinition restRoom));
            Assert.AreEqual(MapNodeType.Rest, restRoom.NodeType);
            Assert.IsNotNull(restRoom.RestPayload);
            Assert.AreEqual(3, restRoom.RestPayload.Options.Count);
            Assert.AreEqual("StardustSupply", restRoom.RestPayload.Options[0].ActionKind);
            Assert.AreEqual(60.0, restRoom.RestPayload.Options[0].Value.Value, 0.0001);
            Assert.AreEqual("NextBattlePrepBuff", restRoom.RestPayload.Options[1].ActionKind);
            Assert.AreEqual("RelicTemperOrBuffDraft", restRoom.RestPayload.Options[2].ActionKind);
            Assert.IsNotNull(restRoom.RestPayload.DialogueTree);
        }

        [Test]
        public void T324_02_ParseShopRoom_RejectsNegativePriceAndEmptyOffers()
        {
            const string emptyOffersJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_SHP_BAD_EMPTY"",
                ""displayName"": ""空商店"",
                ""nodeType"": ""Shop"",
                ""layerMin"": 1,
                ""layerMax"": 3,
                ""weight"": 10,
                ""shop"": { ""offers"": [] }
            }";

            Assert.Throws<RoomDataValidationException>(() =>
                RoomDatabaseJsonLoader.ParseRoomDefinition(emptyOffersJson, "empty_shop.json"));

            const string negativePriceJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_SHP_BAD_PRICE"",
                ""displayName"": ""负价商店"",
                ""nodeType"": ""Shop"",
                ""layerMin"": 1,
                ""layerMax"": 3,
                ""weight"": 10,
                ""shop"": {
                    ""offers"": [
                        { ""offerId"": ""O1"", ""displayName"": ""测试货"", ""itemKind"": ""Consumable"", ""price"": -5, ""stock"": 1 }
                    ]
                }
            }";

            Assert.Throws<RoomDataValidationException>(() =>
                RoomDatabaseJsonLoader.ParseRoomDefinition(negativePriceJson, "neg_price_shop.json"));
        }

        [Test]
        public void T324_03_ParseRestRoom_RejectsMissingRestPayloadAndDuplicateOptionId()
        {
            const string missingPayloadJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_RST_MISSING"",
                ""displayName"": ""缺失休整"",
                ""nodeType"": ""Rest"",
                ""layerMin"": 1,
                ""layerMax"": 3,
                ""weight"": 10
            }";

            Assert.Throws<RoomDataValidationException>(() =>
                RoomDatabaseJsonLoader.ParseRoomDefinition(missingPayloadJson, "missing_rest.json"));

            const string duplicateOptionJson = @"{
                ""schemaVersion"": 1,
                ""roomId"": ""ROOM_RST_DUP"",
                ""displayName"": ""重复选项营地"",
                ""nodeType"": ""Rest"",
                ""layerMin"": 1,
                ""layerMax"": 3,
                ""weight"": 10,
                ""rest"": {
                    ""options"": [
                        { ""optionId"": ""DUP"", ""displayName"": ""A"", ""actionKind"": ""HealPercent"", ""value"": 0.3 },
                        { ""optionId"": ""DUP"", ""displayName"": ""B"", ""actionKind"": ""Upgrade"", ""value"": 1 }
                    ]
                }
            }";

            Assert.Throws<RoomDataValidationException>(() =>
                RoomDatabaseJsonLoader.ParseRoomDefinition(duplicateOptionJson, "dup_rest.json"));
        }
    }
}
