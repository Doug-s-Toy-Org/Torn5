using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Xml;
using Torn;
using Torn.Grids;
using Torn.Report;
using Torn.UI;
using Zoom;

// When setting up a new machine to compile Torn5: if you get 'Could not locate the assembly "NUnit.Framework"',
// go to Solution Explorer, click Switch View to Torn.sln, right-click References, Manage NuGet Packages, Browse for NUnit, install.

namespace TornWeb
{
	[TestFixture]
	public class Test1
	{
		League CreateLeague()
		{
			var league = new League(Path.Combine(Path.GetTempPath(), "TestLeague1.Torn"));

			var team = new LeagueTeam() { Name = "Team A" };
			league.AddTeam(team);

			team.Players.Add(league.AddPlayer(new LeaguePlayer() { Name = "One", Id = "001", Comment = "one" }));
			team.Players.Add(league.AddPlayer(new LeaguePlayer() { Name = "<&>' \"", Id = "002", Comment = "two" }));
			team.Players.Add(league.AddPlayer(new LeaguePlayer() { Name = "Three", Id = "003" }));

			team = new LeagueTeam() { Name = "Team B" };
			league.AddTeam(team);

			team.Players.Add(league.AddPlayer(new LeaguePlayer() { Name = "Four", Id = "004", Comment = "one" }));
			team.Players.Add(league.AddPlayer(new LeaguePlayer() { Name = "One", Id = "001" }));

			team = new LeagueTeam() { Name = "Team C" };
			league.AddTeam(team);

			return league;
		}

		Game AddGame(League league)
		{
			var serverGame = new ServerGame { League = league, Time = new DateTime(2018, 1, 1, 12, 0, 0)};

			var teamDatas = new List<GameTeamData>();

			var teamData = new GameTeamData
			{
				GameTeam = new GameTeam(),
				Players = new List<ServerPlayer>
				{
					new ServerPlayer() { PlayerId = "001", Score = 1000 },
					new ServerPlayer() { PlayerId = "002", Score = 2000 },
					new ServerPlayer() { PlayerId = "003", Score = 3000 }
				}
			};
			teamDatas.Add(teamData);

			teamData = new GameTeamData
			{
				GameTeam = new GameTeam(),
				Players = new List<ServerPlayer>
				{
					new ServerPlayer() { PlayerId = "004", Score = 0 },
					new ServerPlayer() { PlayerId = "nonexistent" }
				}
			};
			teamDatas.Add(teamData);

			var addedGame = league.CommitGame(serverGame, teamDatas, GroupPlayersBy.Alias, "");
			addedGame.Teams[0].Colour = Colour.Red;
			addedGame.Teams[1].Colour = Colour.Green;
			return addedGame;
		}

		void AddTeam(Game game)
		{
			var gameTeam = new GameTeam();
			gameTeam.Time = new DateTime(2018, 1, 1, 12, 0, 0);
			gameTeam.Players.Add(new GamePlayer() { PlayerId = "005", Score = 1000, Colour = Colour.Blue });
			gameTeam.Score = 1000;
			game.Teams.Add(gameTeam);
		}

		[Test]
		public void TestLeagueSaveLoad()
		{
			var league = CreateLeague();

			league.Save("testleague.Torn");

			var league2 = new League();
			league2.Load("testleague.Torn");

			Assert.That(3 == league2.TeamCount(), "Number of teams");
			Assert.That(league2.AnyTeams(), "Any teams");
			Assert.That("Team A" == league2.Teams()[0].Name, "name of team 1");
			Assert.That(3 == league2.Teams()[0].Players.Count, "Number of players on team A");
			Assert.That(2 == league2.Teams()[1].Players.Count, "Number of players on team B");
			Assert.That(0 == league2.Teams()[2].Players.Count, "Number of players on team C");
			Assert.That("<&>' \"" == league2.Teams()[0].Players[1].Name, "Special character in player name");
		}

		[Test]
		public void TestLeagueClone()
		{
			var league = CreateLeague();
			var clone = league.Clone();

			var clonedTeam = clone.LeagueTeam("Team A");
			clonedTeam.Name = "Team A changed";

			Assert.That(3 == clone.TeamCount(), "Number of teams");
			Assert.That("Team A" == league.Teams()[0].Name, "name of team 1");
			Assert.That("Team A changed" == clone.Teams()[0].Name, "name of team 1");

			league.Teams()[0].Name = "Team A also changed";

			Assert.That("Team A also changed" == league.Teams()[0].Name, "name of team 1");
			Assert.That("Team A changed" == clonedTeam.Name, "name of team 1");

			clonedTeam.Players.Add(new LeaguePlayer() { Name = "Four", Id = "004" });
			clonedTeam.Players.Add(new LeaguePlayer() { Name = "Five", Id = "005" });

			Assert.That(3 == league.Teams()[0].Players.Count, "Number of players on team A");
			Assert.That(5 == clonedTeam.Players.Count, "Number of players on cloned team A");
		}

		[Test]
		public void TestLeagueCommit()
		{
			var league = CreateLeague();
			AddGame(league);

			Assert.That(1 == league.GameCount(), "game count");
			Assert.That(league.AnyGames(), "any games");
			Assert.That(1 == league.Played(league.Teams()[0]).Count, "team 0 game count");
			Assert.That(1 == league.Played(league.Teams()[1]).Count, "team 1 game count");
			Assert.That(0 == league.Played(league.Teams()[2]).Count, "team 2 game count");
			Assert.That(league.MostRecentGame() == new DateTime(2018, 1, 1, 12, 0, 0), "most recent game");
		}

		[Test]
		public void TestReportTemplates()
		{
			var reportTemplates = new ReportTemplates();
			reportTemplates.Parse("TeamLadder, Description, ShowColours, ChartType=bar with rug, OrderBy=score, to 2018-09-11 23:59&SoloLadder, ChartType=bar with rug, OrderBy=score, , Drop worst 10% best 10% ");
			Assert.That(2 == reportTemplates.Count, "Number of report templates");
			Assert.That(reportTemplates[0].ReportType == ReportType.TeamLadder, "team ladder");
			Assert.That(reportTemplates[0].Settings.Contains("ShowColours"), "ShowColours");
			Assert.That(reportTemplates[0].To == new DateTime(2018, 09, 11, 23, 59, 00), "to 2018-09-11 23:59");
			Assert.That("bar with rug" == reportTemplates[0].Setting("ChartType"), "ChartType");
			Assert.That(ChartTypeExtensions.ToChartType(reportTemplates[0].Setting("ChartType")) == (ChartType.Bar | ChartType.Rug), "parse ChartType");

			Assert.That(reportTemplates[1].ReportType == ReportType.SoloLadder, "solo ladder");
			Assert.That(reportTemplates[1].Drops != null, "drops");
			Assert.That(reportTemplates[1].Drops.PercentWorst == 10.0, "worst 10%");
			Assert.That(reportTemplates[1].Drops.PercentBest == 10.0, "best 10%");
			Assert.That(reportTemplates[1].Drops.CountWorst == 0, "worst 0");

			var doc = new XmlDocument();
			XmlNode docNode = doc.CreateXmlDeclaration("1.0", "UTF-8", null);
			doc.AppendChild(docNode);
			XmlNode bodyNode = doc.CreateElement("body");
			doc.AppendChild(bodyNode);

			reportTemplates.ToXml(doc, bodyNode);

			var reportTemplates2 = new ReportTemplates();
			reportTemplates2.FromXml(bodyNode.FirstChild);

			Assert.That(2 == reportTemplates2.Count, "XML Number of report templates");
			Assert.That(reportTemplates2[0].ReportType == ReportType.TeamLadder, "XML team ladder");
			Assert.That(reportTemplates2[0].Settings.Contains("ShowColours"), "XML ShowColours");
			Assert.That(reportTemplates2[0].To == new DateTime(2018, 09, 11, 23, 59, 00), "XML to 2018-09-11 23:59");
			Assert.That("bar with rug" == reportTemplates2[0].Setting("ChartType"), "XML ChartType");
			Assert.That(ChartTypeExtensions.ToChartType(reportTemplates2[0].Setting("ChartType")) == (ChartType.Bar | ChartType.Rug), "XML parse ChartType");

			Assert.That(reportTemplates2[1].ReportType == ReportType.SoloLadder, "XML solo ladder");
			Assert.That(reportTemplates2[1].Drops != null, "XML drops");
			Assert.That(reportTemplates2[1].Drops.PercentWorst == 10.0, "XML worst 10%");
			Assert.That(reportTemplates2[1].Drops.PercentBest == 10.0, "XML best 10%");
			Assert.That(reportTemplates2[1].Drops.CountWorst == 0, "XML worst 0");
		}

		[Test]
		public void TestHandicap()
		{
			var h = Handicap.Parse("100%");
			Assert.That(h.Value, Is.EqualTo(100), "handicap is 100");
			Assert.That(h.IsZero(), "handicap is 100%");
			Assert.That(h.Style, Is.EqualTo(HandicapStyle.Percent));

			h = Handicap.Parse("+0");
			Assert.That(h.Value, Is.Zero, "handicap is 0");
			Assert.That(h.IsZero(), "handicap is +0");
			Assert.That(h.Style, Is.EqualTo(HandicapStyle.Plus));

			h = Handicap.Parse("-0");
			Assert.That(h.IsZero(), "handicap is -0");
			Assert.That(h.Style, Is.EqualTo(HandicapStyle.Minus));

			h = Handicap.Parse("0");
			Assert.That(h.Value, Is.Zero, "handicap is still 0");

			h = Handicap.Parse("101%");
			Assert.That(h.Apply(1000), Is.EqualTo(1010));
			h = Handicap.Parse("+1");
			Assert.That(h.Apply(1000), Is.EqualTo(1001));
			h = Handicap.Parse("-1");
			Assert.That(h.Apply(1000), Is.EqualTo(999));
		}

		[Test]
		public void TestFixtureParse()
		{
			var league = CreateLeague();
			var fixture = new Fixture();
			fixture.Teams.Populate(league.Teams());

			Assert.That(3 == fixture.Teams.Count, "fixture teams = 3");
			Assert.That("Team B" == fixture.Teams[1].Name, "fixture Team B");

			AddGame(league);
			fixture.Games.Parse(league, fixture.Teams);

			Assert.That(1 == fixture.Games.Count, "fixture games = 1");
			Assert.That(new DateTime(2018, 1, 1, 12, 0, 0) == fixture.Games[0].Time, "fixture game time");
			Assert.That(2 == fixture.Games[0].Teams.Count, "fixture game team count");
			Assert.That(Colour.Red == fixture.Games[0].Teams[fixture.Teams[0]], "fixture game team colour");
			Assert.That(Colour.Green == fixture.Games[0].Teams[fixture.Teams[1]], "fixture game team colour");

			fixture.Games.Clear();
			var firstGame = league.Games()[0];
			Assert.That(fixture.BestMatch(firstGame) is null, "match game null");

			var lines = new string[] { "row", "b..", "y.p" };
			fixture.Games.Parse(lines, fixture.Teams, null, null);

			Assert.That(3 == fixture.Games.Count, "fixture games = 3");
			Assert.That(Colour.Red == fixture.Games[0].Teams[fixture.Teams[0]], "fixture game team colour");
			Assert.That(Colour.Blue == fixture.Games[0].Teams[fixture.Teams[1]], "fixture game team colour");
			Assert.That(Colour.Yellow == fixture.Games[0].Teams[fixture.Teams[2]], "fixture game team colour");
			Assert.That(Colour.Orange == fixture.Games[1].Teams[fixture.Teams[0]], "fixture game team colour");
			Assert.That(Colour.White == fixture.Games[2].Teams[fixture.Teams[0]], "fixture game team colour");
			Assert.That(Colour.Purple == fixture.Games[2].Teams[fixture.Teams[2]], "fixture game team colour");

			var grid = fixture.Games.ToGrid(fixture.Teams);
			Assert.That(3 == grid.Length);
			Assert.That("ROW" == grid[0]);
			Assert.That("B.." == grid[1]);
			Assert.That("Y.P" == grid[2]);

			AddGame(league);
			Assert.That(fixture.Games[0], Is.SameAs(fixture.BestMatch(firstGame)), "match game 1");
			fixture.Games.Parse("8:00\t2\t1\t3", fixture.Teams);
			Assert.That(fixture.Games[0], Is.SameAs(fixture.BestMatch(firstGame)), "match game 1 again");
			fixture.Games.Parse("8:00z1z2zz3", fixture.Teams, 'z');
			Assert.That(fixture.Games[4], Is.SameAs(fixture.BestMatch(firstGame)), "match game 4");

			fixture.Games.Parse("8:02\t2\t1\t3\t4\t5", fixture.Teams);
			Assert.That(fixture.Games[5].Teams.Count, Is.EqualTo(5));
			Assert.That(fixture.Games[5].Teams.ContainsValue(Colour.Cyan), "when 5 or less teams, assign colours");

			fixture.Games.Parse("8:03\t2\t1\t3\t4\t5\t6", fixture.Teams);
			Assert.That(!fixture.Games[6].Teams.ContainsValue(Colour.Cyan), "when 6 or more teams, don't assign colours");
		}

		[Test]
		public void TestRingGrid()
		{
			var f = new Fixture();

			new RingGrid().GenerateRingGrid(f, Teams(15), 4, 3, 6, new DateTime(2026, 1, 1, 12, 0, 0), 15, false);
			Assert.That(f.Games.Count, Is.EqualTo(8));

			new RingGrid().GenerateRingGrid(f, Teams(30), 4, 3, 6, new DateTime(2026, 1, 1, 12, 0, 0), 15, false);
			Assert.That(f.Games.Count, Is.EqualTo(16));

			var gridFinder = new GridFinder();
			gridFinder.Sessions.Add(new Session() { Start = new DateTime(2026, 1, 1, 12, 0, 0), First = 0, Last = 15 });

			gridFinder.SetupColours(new List<Colour>() { Colour.Red, Colour.Blue, Colour.Pink }, 4, 3, false);  // Manually supply some colours.
			Assert.That(gridFinder.Colours.Count, Is.EqualTo(12));
			Assert.That(gridFinder.Colours, Does.Contain(Colour.Pink));

			gridFinder.SetupColours(new List<Colour>(), 4, 3, true);  // Let SetupColours pick colours by itself.
			Assert.That(gridFinder.Colours.Count, Is.EqualTo(24));
			Assert.That(gridFinder.Colours, Does.Contain(Colour.Green));

			gridFinder.SetupFromFixture(f);
			Assert.That(gridFinder.Details, Does.Not.Contain("back-to-back"));  // i.e. that back-to-back score is 0; i.e. no teams play twice in a row.

			new RingGrid().GenerateRingGrid(f, Teams(30), 4, 3, 6, new DateTime(2026, 1, 1, 12, 0, 0), 15, true);  // A ring grid with referees.
			gridFinder.SetupColours(new List<Colour>(), 4, 3, false);  // SetupColours' referees parameter is false here, and this is OK because existing referees continue to exist even if not listed in Colours.
			Assert.That(f.Games.Count, Is.EqualTo(16));
			Assert.That(f.Games[10].Teams.Count(kv => kv.Value == Colour.Blue) == 3);
			Assert.That(f.Games[10].Teams.Count(kv => kv.Value == Colour.Referee) == 12);

			var teams = Teams(30);
			new RingGrid().GenerateRingGrid(f, teams, 4, 3, 6, new DateTime(2026, 1, 1, 12, 0, 0), 15, false);  // A ring grid without referees...
			gridFinder.SetupColours(new List<Colour>(), 4, 3, false);
			Assert.That(f.Games[10].Teams.Count(kv => kv.Value == Colour.Referee) == 0);

			new RingGrid().AddReferees(f, teams, 0);  // ... that we then add referees to.
			gridFinder.SetupFromFixture(f);
			Assert.That(f.Games[10].Teams.Count(kv => kv.Value == Colour.Referee) == 12);
		}

		private List<LeagueTeam> Teams(int n) => new List<LeagueTeam>(Enumerable.Range(1, n).Select(i => new LeagueTeam() { Name = "Teem " + i.ToString(), TeamId = i }));

		[Test]
		public void TestScoreAndPoints()
		{
			var league = CreateLeague();
			league.VictoryPoints.Add(6.0);
			league.VictoryPoints.Add(4.0);
			league.VictoryPoints.Add(2.0);

			AddGame(league);
			var firstGame = league.Games()[0];

			AddTeam(firstGame);
			AddTeam(firstGame);
			AddTeam(firstGame);

			Assert.That(league.CalculateScore(firstGame.Teams[0]), Is.EqualTo(6000));
			Assert.That(league.CalculateScore(firstGame.Teams[1]), Is.EqualTo(0));
			Assert.That(league.CalculateScore(firstGame.Teams[2]), Is.EqualTo(1000));

			Assert.That(league.CalculatePoints(firstGame.Teams[0], GroupPlayersBy.Alias), Is.EqualTo(6.0), "6000 - 1st");
			Assert.That(league.CalculatePoints(firstGame.Teams[1], GroupPlayersBy.Alias), Is.EqualTo(0.0), "0 - 5th");
			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Alias), Is.EqualTo(2.0), "1000 - tied 2nd/3rd/4th A");
			Assert.That(league.CalculatePoints(firstGame.Teams[3], GroupPlayersBy.Alias), Is.EqualTo(2.0), "1000 - tied 2nd/3rd/4th B");
			Assert.That(league.CalculatePoints(firstGame.Teams[4], GroupPlayersBy.Alias), Is.EqualTo(2.0), "1000 - tied 2nd/3rd/4th C");

			Assert.That(league.CalculatePoints(firstGame.Teams[0], GroupPlayersBy.Lotr), Is.EqualTo(6.0), "6000 - 1st");
			Assert.That(league.CalculatePoints(firstGame.Teams[1], GroupPlayersBy.Lotr), Is.EqualTo(6.0), "0 - 1st");
			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Lotr), Is.EqualTo(4.0), "1000 - tied 1st/2nd/3rd A");
			Assert.That(league.CalculatePoints(firstGame.Teams[3], GroupPlayersBy.Lotr), Is.EqualTo(4.0), "1000 - tied 1st/2nd/3rd B");
			Assert.That(league.CalculatePoints(firstGame.Teams[4], GroupPlayersBy.Lotr), Is.EqualTo(4.0), "1000 - tied 1st/2nd/3rd C");

			league.VictoryPointsProportional = 9.0;

			Assert.That(league.CalculatePoints(firstGame.Teams[0], GroupPlayersBy.Alias), Is.EqualTo(12.0), "VictoryPointsProportional 1st");
			Assert.That(league.CalculatePoints(firstGame.Teams[1], GroupPlayersBy.Alias), Is.EqualTo(0.0), "VictoryPointsProportional 5th");
			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Alias), Is.EqualTo(3.0), "VictoryPointsProportional tied 2nd/3rd/4th");

			league.VictoryPointsProportional = 0.0;
			league.HalfVps = true;
			firstGame.Teams[2].Players[0].SetIsEliminated(true);
			firstGame.Teams[3].Players[0].SetIsEliminated(true);
			firstGame.Teams[4].Players[0].SetIsEliminated(true);

			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Alias), Is.EqualTo(1.0), "HalfVps");

			league.HalfVps = false;
			league.ZeroVps = true;
			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Alias), Is.EqualTo(0.0), "ZeroVps");

			league.SweepBonus = 10;
			Assert.That(league.CalculatePoints(firstGame.Teams[0], GroupPlayersBy.Alias), Is.EqualTo(6.0), "no sweep bonus");
			firstGame.Teams[1].Players[0].SetIsEliminated(true);
			firstGame.Teams[1].Players[1].SetIsEliminated(true);
			Assert.That(league.CalculatePoints(firstGame.Teams[0], GroupPlayersBy.Alias), Is.EqualTo(16.0), "sweep bonus");

			// Add tests for HitsTieBreak, ZeroedTieBreak.
			league.ZeroVps = false;
			league.ZeroElimed = true;
			foreach (var gameTeam in firstGame.Teams)
				gameTeam.Score = league.CalculateScore(gameTeam);

			Assert.That(league.CalculatePoints(firstGame.Teams[1], GroupPlayersBy.Alias), Is.EqualTo(1.5), "Team 2 tied 2nd/3rd/4th/5th");
			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Alias), Is.EqualTo(1.5), "Team 3 tied 2nd/3rd/4th/5th");

			league.ZeroedTieBreak = true;
			Assert.That(league.CalculatePoints(firstGame.Teams[1], GroupPlayersBy.Alias), Is.EqualTo(0.0), "Team 2 loses ZeroedTieBreak");
			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Alias), Is.EqualTo(2.0), "Teams 3,4,5 win ZeroedTieBreak");

			league.ZeroedTieBreak = false;
			league.HitsTieBreak = true;
			firstGame.Teams[1].Players[0].HitsBy = 1;
			Assert.That(league.CalculatePoints(firstGame.Teams[1], GroupPlayersBy.Alias), Is.EqualTo(4.0), "Team 2 wins HitsTieBreak");
			Assert.That(league.CalculatePoints(firstGame.Teams[2], GroupPlayersBy.Alias), Is.EqualTo(2.0 / 3), "Teams 3,4,5 lose HitsTieBreak");
		}

		LaserGameServer stubServer;
		LaserGameServer jsonServer;

		[Test]
		public void TestJsonServer()
		{
			var webOutput = new WebOutput(8080);
			stubServer = new StubServer();

			webOutput.GetGames = stubServer.GetGames;
			webOutput.PopulateGame = stubServer.PopulateGame;
			webOutput.Players = stubServer.GetPlayers;
			webOutput.Leagues = new Holders();
			webOutput.Elapsed = Elapsed;

			jsonServer = new JsonServer();
			Assert.That(jsonServer.GameTimeElapsed(), Is.EqualTo(new TimeSpan(0, 0, 42)), "jsonServer time");

			var games = jsonServer.GetGames();
			Assert.That(3 == games.Count);

			webOutput.Dispose();
		}

		int Elapsed()
		{
			if (stubServer == null)
				return -3;
			else if (!stubServer.Connected)
				return -2;

			var timeElapsed = stubServer.GameTimeElapsed();

			if (timeElapsed == TimeSpan.Zero)
				return -1;
			else
				return (int)timeElapsed.TotalSeconds;
		}

		[Test]
		public void TestUtility()
		{
			Assert.That("one" == "one two three".FirstWord(), "FirstWord()");
			Assert.That("three" == "one two three".LastWord(), "LastWord()");

			Assert.That("one two" == Utility.JoinWithoutDuplicate("one", "two"), "JoinWithoutDuplicate 12");
			Assert.That("one two three four" == Utility.JoinWithoutDuplicate("one two", "three four"), "JoinWithoutDuplicate 1234");
			Assert.That("one two three" == Utility.JoinWithoutDuplicate("one two", "two three"), "JoinWithoutDuplicate 123");
			Assert.That("one twos three" == Utility.JoinWithoutDuplicate("one twos", "two three"), "JoinWithoutDuplicate 12s3");
			Assert.That("one twos three" == Utility.JoinWithoutDuplicate("one two", "twos three"), "JoinWithoutDuplicate 12s3 again");

			Assert.That("dogs" == Utility.Pluralise("dog"), "pluralise dog");
			Assert.That("mouths" == Utility.Pluralise("mouth"), "pluralise mouth");
			Assert.That("photos" == Utility.Pluralise("photo"), "pluralise photo");
			Assert.That("buses" == Utility.Pluralise("bus"), "pluralise bus");
			Assert.That("axes" == Utility.Pluralise("axis"), "pluralise axis");
			Assert.That("fairies" == Utility.Pluralise("fairy"), "pluralise fairy");
			Assert.That("monkeys" == Utility.Pluralise("monkey"), "pluralise monkey");
		}

		[Test]
		public void TestTeamBox()
		{
			var league = CreateLeague();
			league.Save();
			var game = AddGame(league);

			var form = CreateUI();

			PlayersBox playersBox = null;
			TeamBox teamBox = null;
			TeamBox teamBox2 = null;

			foreach (Control control in form.Controls)
			{
				if (control is PlayersBox pb)
					playersBox = pb;

				if (control is TeamBox tb)
				{
					if (teamBox == null)
						teamBox = tb;
					else
						teamBox2 = tb;
				}
			}

			playersBox.LoadGame(league, game.ServerGame);

			teamBox.League = league;

			Assert.That(teamBox.Empty(), Is.True);
			Assert.That(teamBox.Score, Is.EqualTo(0));

			teamBox.Accept(playersBox.Players());

			Assert.That(teamBox.Empty(), Is.False, "teamBox Accept players.");
			Assert.That(teamBox.Score, Is.EqualTo(6000));
			Assert.That(teamBox.LeagueTeam.TeamId, Is.EqualTo(league.Teams()[0].TeamId));

			var recalculate = teamBox.GetType().GetMethod("Recalculate", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
			teamBox.GameTeam.Adjustment = -1000;
			recalculate.Invoke(teamBox, new object[] { false });

			Assert.That(teamBox.Score, Is.EqualTo(5000));

			teamBox.Clear();

			Assert.That(teamBox.Empty(), Is.True, "teamBox Clear.");

			playersBox.LoadGame(league, game.ServerGame);
			teamBox2.Accept(playersBox.Players());

			teamBox.Accept(teamBox2.Players());

			Assert.Multiple(() =>
			{
				Assert.That(teamBox.Empty(), Is.False, "teamBox Accept players from teamBox2.");
				Assert.That(teamBox2.Empty(), Is.True);
				Assert.That(teamBox.Score, Is.EqualTo(6000));
				Assert.That(teamBox2.Score, Is.EqualTo(0));
			});

		}

		Form CreateUI()
		{
			var form = new Form();

			form.Controls.Add(new PlayersBox());
			form.Controls.Add(new TeamBox());
			form.Controls.Add(new TeamBox());

			return form;
		}

		[Test]
		public void TestReportLineBreak()
		{
			ZoomReport report = new ZoomReport("title");
			var method = report.GetType().GetMethod("BreakText", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

			Assert.Multiple(() =>
			{
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "one two", 2 })), Is.EqualTo(new string[] { "one", "two" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "one two", 4 })), Is.EqualTo(new string[] { "one", "two" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "one two three", 3 })), Is.EqualTo(new string[] { "one", "two", "three" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "one two three", 2 })), Is.EqualTo(new string[] { "one two", "three" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "one two three four", 2 })), Is.EqualTo(new string[] { "one two", "three four" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "one two three verylongwordgoeshereandgoesonforquiteabit", 2 })), Is.EqualTo(new string[] { "one two three", "verylongwordgoeshereandgoesonforquiteabit" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "verylongwordgoeshereandgoesonforquiteabit two three four", 2 })), Is.EqualTo(new string[] { "verylongwordgoeshereandgoesonforquiteabit", "two three four" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "ZLTAC Teams 2026 Round Robin Colour Performance from 28/02/2026 to 3/03/2026", 3 })), Is.EqualTo(new string[] { "ZLTAC Teams 2026 Round", "Robin Colour Performance", "from 28/02/2026 to 3/03/2026" }));
				Assert.That(BreakTextStrings(method.Invoke(report, new object[] { "ZLTAC Teams 2026 Round Robin Colour Performance from 28/02/2026 to 3/03/2026", 4 })), Is.EqualTo(new string[] { "ZLTAC Teams 2026", "Round Robin Colour", "Performance from", "28/02/2026 to 3/03/2026" }));
			});
		}

		string[] BreakTextStrings(object o) => (((string[], float))o).Item1;

		[Test]
		public void TestZCellFormatNumber()
		{
			var cell = new ZCell();
			var method = cell.GetType().GetMethod("FormatNumber", BindingFlags.NonPublic | BindingFlags.Instance);

			Assert.Multiple(() =>
			{
				Assert.That(method.Invoke(cell, new object[] { null, null, null }), Is.EqualTo(null));
				Assert.That(method.Invoke(cell, new object[] { "test", null, null }), Is.EqualTo("test"));
				Assert.That(method.Invoke(cell, new object[] { "1.0", 1.0, "N1" }), Is.EqualTo("1.0"));
				Assert.That(method.Invoke(cell, new object[] { "1.0", 1.0, "n1" }), Is.EqualTo("1\u2008\u2002"));
				Assert.That(method.Invoke(cell, new object[] { "0.0", 0.0, "N1" }), Is.EqualTo("0.0"));
				Assert.That(method.Invoke(cell, new object[] { "0.0", 0.0, "n1" }), Is.EqualTo("0\u2008\u2002"));
				Assert.That(method.Invoke(cell, new object[] { "0.0", 0.0, "E1" }), Is.EqualTo("0\u00D710\u2070"));  // 0x10^0
				Assert.That(method.Invoke(cell, new object[] { "0.0", 0.0, "G1" }), Is.EqualTo("0.0\u2002\u2002\u2002"));
				Assert.That(method.Invoke(cell, new object[] { null, 0.0000123, "G2" }), Is.EqualTo("1.2\u00D710\u207B\u2075"));  // 1.2x10^-5
				Assert.That(method.Invoke(cell, new object[] { null, 0.000123, "G3" }), Is.EqualTo("0.000123"));
				Assert.That(method.Invoke(cell, new object[] { null, 0.000123, "G2" }), Is.EqualTo("0.00012"));
				Assert.That(method.Invoke(cell, new object[] { null, 0.000126, "G2" }), Is.EqualTo("0.00013"));
				Assert.That(method.Invoke(cell, new object[] { null, -0.0000123, "G2" }), Is.EqualTo("-1.2\u00D710\u207B\u2075"));  // -1.2x10^-5
				Assert.That(method.Invoke(cell, new object[] { null, -0.000123, "G2" }), Is.EqualTo("-0.00012"));
			});
		}
	}

	public class StubServer : LaserGameServer
	{
		public StubServer() { }

		protected override bool GetConnected()
		{
			return true;
		}

		public override TimeSpan GameTimeElapsed()
		{
			return new TimeSpan(0, 0, 42);
		}

		public override List<ServerGame> GetGames()
		{
			var games = new List<ServerGame>();

			games.Add(NewGame(11, new DateTime(2018, 1, 1, 12, 0, 0), new DateTime(2018, 1, 1, 12, 12, 0), "League"));
			games.Add(NewGame(12, new DateTime(2018, 1, 1, 12, 15, 0), new DateTime(2018, 1, 1, 12, 27, 0), "League"));
			games.Add(NewGame(13, new DateTime(2018, 1, 1, 12, 30, 0), new DateTime(2018, 1, 1, 12, 42, 0), "League"));

			return games;
		}

		ServerGame NewGame(int gameId, DateTime startTime, DateTime endTime, string description)
		{
			ServerGame game = new ServerGame();
			game.GameId = 11;
			game.Time = new DateTime(2018, 1, 1, 12, 0, 0);
			game.EndTime = new DateTime(2018, 1, 1, 12, 12, 0);
			game.Description = "League";
			game.OnServer = true;

			return game;
		}

		public override void PopulateGame(ServerGame game)
		{
			game.Players.Add(NewServerPlayer(Colour.Red, "RONiN 441", "1-50-50", "pack1", 1001));
			game.Players.Add(NewServerPlayer(Colour.Green, "", "", "pack2", 2001));
			game.Players.Add(NewServerPlayer(Colour.Red, "C", "1-50-3", "pack3", 3001));
		}

		ServerPlayer NewServerPlayer(Colour colour, string alias, string id, string pack, int score)
		{
			var player = new ServerPlayer
			{
				Colour = colour,
				Score = score,
				Pack = pack
			};
			if (!string.IsNullOrEmpty(id))
				player.PlayerId = id;
			if (!string.IsNullOrEmpty(alias))
				player.Alias = alias;
			player.ServerPlayerId = player.Alias;
			return player;
		}

		public override List<LaserGamePlayer> GetPlayers(string mask)
		{
			return new List<LaserGamePlayer>
			{
				NewGamePlayer("RONiN 441", "1-50-50"),
				NewGamePlayer("B", "1-50-2"),
				NewGamePlayer("C", "1-50-3")
			};
		}

		public override List<LaserGamePlayer> GetPlayers(string mask, List<LeaguePlayer> players)
		{
			return GetPlayers(mask);
		}

		LaserGamePlayer NewGamePlayer(string alias, string id)
		{
			return new LaserGamePlayer
			{
				Alias = alias,
				Id = id
			};
		}
	}
}
