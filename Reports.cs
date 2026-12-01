using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Torn5;
using Zoom;

namespace Torn.Report
{
	/// <summary>Store the number or percentage of game scores or score ratios that should be dropped from each player's or team's list before calculating their average.</summary>
	public class Drops
	{
		/// <summary>Percentage of games to drop from bottom end of list -- e.g. if set to 10, the players'/teams' worst 10% of games will be dropped.</summary>
		public double PercentWorst { get; set; }
		/// <summary>Percentage of games to drop from top end of list -- e.g. if set to 10, the players'/teams' best 10% of games will be dropped.</summary>
		public double PercentBest { get; set; }
		/// <summary>Number of games to drop from bottom end of list -- e.g. if set to 2, the players'/teams' worst 2 games will be dropped.</summary>
		public int CountWorst { get; set; }
		/// <summary>Number of games to drop from bottom end of list -- e.g. if set to 2, the players'/teams' best 2 games will be dropped.</summary>
		public int CountBest { get; set; }

		public Drops()
		{
			PercentWorst = 0.0;
			PercentBest = 0.0;
			CountWorst = 0;
			CountBest = 0;
		}

		public Drops Clone()
		{
			return new Drops() { PercentWorst = PercentWorst, PercentBest = PercentBest, CountWorst = CountWorst, CountBest = CountBest };
		}

		public int CountAfterDrops(int count)
		{
			return count - DropWorst(count) - DropBest(count);
		}

		public List<T> Drop<T>(List<T> scores)
		{
			scores.Sort();

			int count = scores.Count();

			int dropBest = DropBest(count);
			if (dropBest > 0)
				scores.RemoveRange(count - dropBest, dropBest);

			int dropWorst = DropWorst(count);
			if (dropWorst > 0)
				scores.RemoveRange(0, dropWorst);

			return scores;
		}

		public int DropWorst(int count)
		{
			return Math.Min(Math.Max(CountWorst, (int)Math.Truncate(PercentWorst / 100 * count)), count - 1);
		}

		public int DropBest(int count)
		{
			return Math.Min(Math.Max(CountBest, (int)Math.Truncate(PercentBest / 100 * count)), count - 1);
		}

		public bool HasDrops()
		{
			return PercentWorst > 0 || PercentBest > 0 || CountWorst > 0 || CountBest > 0;
		}
	}

	/// <summary>Used to hold data for one team while calculating and sorting a team ladder.</summary>
	public class TeamLadderEntry : IComparable<TeamLadderEntry>
	{
		public LeagueTeam Team { get; set; }
		public double Score { get; set; } // Scores and ScoreList entries can be actual scores, or score ratios, as needed.
		public double ZeroedScore { get; set; } // Scores and ScoreList entries can be actual scores, or score ratios, as needed.
		public double Points { get; set; }
		public List<double> ScoreList { get; set; }
		public List<double> ZeroedScoreList { get; set; }
		public int Dropped { get; set; }  // Number of scores dropped. Maintained by caller.

		public TeamLadderEntry()
		{
			ScoreList = new List<double>();
			ZeroedScoreList = new List<double>();
			Score = 0;
			ZeroedScore = 0;
			Points = 0;
			Dropped = 0;
		}

		public int CompareTo(TeamLadderEntry entry)
		{
			double result = entry.Points - Points;

			if (result == 0)
				result = entry.Score - Score;

			if (result == 0)
				result = entry.ZeroedScore - ZeroedScore;

			return Math.Sign(result);
		}

		public override string ToString()
		{
			return "TeamLadderEntry " + (Team == null ? "null Team" : "Team " + Team.ToString()) + ": " + Score.ToString() + ", " + Points.ToString();
		}
	}

	public class CompareTeamsScaled : IComparer<TeamLadderEntry>
	{
		public int Compare(TeamLadderEntry entry1, TeamLadderEntry entry2)
		{
			int entry1Games = entry1.ScoreList.Count();
			int entry2Games = entry2.ScoreList.Count();

			double result = entry1Games == 0 && entry2Games == 0 ? 0 :
							entry1Games == 0 ? 1 :
							entry2Games == 0 ? -1 :
							entry2.Points / entry2Games - entry1.Points / entry1Games;

			if (result == 0)
				result = entry2.Score - entry1.Score;

			if (result == 0)
				result = entry2.ZeroedScore - entry1.ZeroedScore;

			return Math.Sign(result);
		}
	}

	/// <summary>Ladders, game-by-game, etc. Functions in this class mostly build and return a ZoomReport.</summary>
	public static class Reports
	{
		/// <summary>Start with teams in rank order implied by prior games; follow teams through games, moving up/down as they win/lose; see their final rank.</summary>
		public static ZoomReport AscensionWithArrows(League league, List<Game> games, ReportTemplate rt)
		{
			ZoomReport report = new ZoomReport(ReportTitle("Ascension", league, rt));

			if (!games.Any())
				return FinishReport(report, games, rt);

			var firstAscensionGameTime = games.First().Time;
			var ladder = Ladder(league, league.Games().Where(g => g.Time < firstAscensionGameTime).ToList(), new ReportTemplate());
			if (!ladder.Any())
				return WithDescription(report, "No games were found before the range selected for reporting. This report needs games before the ascension to give initial ladder positions for each team.");

			var currentLadder = new Dictionary<int?, int>();  // Key: TeamId. Value: current ladder rank, where 0 is top of ladder.
			for (int i = 0; i < ladder.Count; i++)
			{
				report.AddRow(new ZRow());  // Add a row for each team.
				currentLadder.Add(ladder[i].Team.TeamId, currentLadder.Count);
			}

			bool hasPoints = league.IsPoints(games) && rt.FindSetting("ignorePoints") == 0;

			var nextColumnArrows = new List<Arrow>();

			// Create columns.
			for (int g = 0; g < games.Count; g++)
			{
				int startCol = report.Columns.Count - 1;
				var game = games[g];

				report.AddColumn(new ZColumn()).Arrows.AddRange(nextColumnArrows);
				nextColumnArrows.Clear();

				report.AddColumn(new ZColumn(game.Time.ToShortTimeString(), ZAlignment.Integer | ZAlignment.Overflow) { Hyper = GameHyper(game, rt) });  // Game scores.

				if (hasPoints)
					report.AddColumn(new ZColumn("Points") { Rotate = true });

				var ranksUpForGrabs = currentLadder.Where(kv => game.Teams.Any(gt => gt.TeamId == kv.Key)).Select(kv => kv.Value).OrderBy(x => x).ToList();
				var orderedGameTeams = game.Teams.OrderByDescending(gt => gt.Points).ThenByDescending(gt => gt.Score).ThenByDescending(gt => gt.GetZeroedScore()).ToList();
				for (int gt = 0; gt < orderedGameTeams.Count; gt++)
				{
					var gameTeam = orderedGameTeams[gt];
					var leagueTeam = league.LeagueTeam(gameTeam);
					var rowIndex = currentLadder[gameTeam.TeamId];
					var row = report.Rows[rowIndex];
					row.Force(startCol);

					row.Add(new ZCell(leagueTeam.Name) { Tag = leagueTeam });
					if (g > 0 && !games[g - 1].Teams.Any(gt2 => gt2.TeamId == gameTeam.TeamId))  // If there's room to the left,
						row.Last().Alignment = ZAlignment.Right | ZAlignment.Overflow;  // overflow leftward.

					row.Add(new ZCell(gameTeam.Score, ChartType.Bar, "N0", gameTeam.Colour.ToColor()));

					if (hasPoints)
						row.Add(new ZCell(gameTeam.Points));

					// Update currentLadder.
					currentLadder[gameTeam.TeamId] = ranksUpForGrabs[gt];

					// Draw an arrow from this team's old rank to their new rank in their next game.
					var arrow = new Arrow();
					arrow.From.Add(new ZArrowEnd(rowIndex, 5));
					arrow.To.Add(new ZArrowEnd(ranksUpForGrabs[gt], 5) { Expand = true });
					arrow.Color = Utility.StringToColor(leagueTeam.Name);
					nextColumnArrows.Add(arrow);
				}

				bool backToBack = g < games.Count - 1 && games[g + 1].Teams.Any(gt => game.Teams.Any(gt2 => gt2.TeamId == gt.TeamId));
				if (backToBack)
				{
					report.AddColumn(new ZColumn()).Arrows.AddRange(nextColumnArrows);
					nextColumnArrows.Clear();
				}
			}

			report.AddColumn(new ZColumn()).Arrows.AddRange(nextColumnArrows);  // Show remaining arrows.
			report.AddColumn(new ZColumn());  // Column for the final rankings of teams in the last ascension gaame.

			var laddertoTeamId = currentLadder.ToDictionary(kv => kv.Value, kv => kv.Key);
			var lastAscensionGameTime = games.Last().Time;
			var laterGames = league.Games().Where(g => g.Time > lastAscensionGameTime).ToList();
			var laterTeamIds = laterGames.SelectMany(g => g.Teams.Select(gt => gt.TeamId));

			// At the end of each row show each team's final ranking.
			for (int i = 0; i < report.Rows.Count && i < currentLadder.Count; i++)
			{
				var row = report.Rows[i];
				row.Add(new ZCell());

				bool teamInLaterGames = laterTeamIds.Contains(laddertoTeamId[i]);

				// For teams that have reached grand finals, pad cells to second-last column.
				if (teamInLaterGames)
					while (row.Count < report.Columns.Count - 1)
						row.Add(new ZCell());

				var alignment = row.Count < report.Columns.Count - 1 && !laterTeamIds.Contains(laddertoTeamId[i]) ? ZAlignment.Left | ZAlignment.Overflow : ZAlignment.None;
				row.Add(new ZCell((teamInLaterGames ? "" : Utility.Ordinate(i + 1) + ": ") + league.LeagueTeam(laddertoTeamId[i]).Name) { Alignment = alignment });
			}

			if (rt.Settings.Contains("Description"))
				report.Description = "Each column is one game. Follow arrows to see how a team performs.";

			return FinishReport(report, games, rt);
		}

		/// <summary>How many times does each colour come 1st, 2nd, 3rd (etc)?</summary>
		public static ZoomReport ColourReport(List<League> leagues, List<Game> games, ReportTemplate rt)
		{
			ZoomReport report = new ZoomReport(ReportTitle("Colour Performance", leagues.Count == 1 ? leagues.First() : null, rt), "Rank", "center");

			var coloursUsed = games.SelectMany(g => g.Teams.Select(t => t.Colour)).Distinct();
			var colourTotals = new Dictionary<Colour, List<int>>();
			foreach (Colour c in coloursUsed)
				colourTotals.Add(c, new List<int>());

			foreach (Game game in games)
				for (int i = 0; i < game.Teams.Count; i++)
				{
					// Add the team's rank in this game to the colourTotals.
					var gameTeam = game.Teams[i];

					while (colourTotals[gameTeam.Colour].Count <= i)
						colourTotals[gameTeam.Colour].Add(0);
					if (i > -1)
						colourTotals[gameTeam.Colour][i]++;
				}

			coloursUsed = coloursUsed.OrderBy(c => -colourTotals[c].FirstOrDefault());

			foreach (Colour c in coloursUsed)
				report.AddColumn(new ZColumn(c.ToString(), ZAlignment.Integer));

			int maxRank = games.Any() ? games.Max(g => g.Teams.Count) : 0;

			for (int rank = 0; rank < maxRank; rank++)
			{
				ZRow row = report.AddRow(new ZRow());
				row.Add(new ZCell(Utility.Ordinate(rank + 1)));

				foreach (Colour c in coloursUsed)
					if (colourTotals[c].Count > rank)
						row.Add(BlankZero(colourTotals[c][rank], ChartType.Bar, c.ToColor()));
					else
						row.Add(new ZCell("", c.ToColor()));
			}

			var sameWidths = new List<ZColumn>();
			for (int i = 1; i < report.Columns.Count; i++)
				sameWidths.Add(report.Columns[i]);
			report.SameWidths.Add(sameWidths);

			report.MaxChartByColumn = false;

			if (rt.Settings.Contains("Description"))
				report.Description = "This report shows the total number of firsts, seconds and thirds that were scored by each colour.";

			FinishReport(report, games, rt);

			return report;
		}

		/// <summary>Every player in every game. Useful for data export.</summary>
		public static ZoomReport EverythingReport(League league, List<Game> games, ReportTemplate rt)
		{
			var report = new ZoomReport(string.IsNullOrEmpty(rt.Title) ? league.Title + " Everything Report" : rt.Title + FromTo(league.Games(), rt.From, rt.To),
											   "Player,Pack,Team,Rank,Score,Tags +,Tags -,Tag Ratio,Score Ratio,TR\u00D7SR,Destroys,Denies,Got Denied,Yellow Card,Red Card",
											   "left,left,left,integer,integer,integer,integer,float,float,float,integer,integer,integer,integer,integer,integer",
											   ",,,,,Tags,Tags,Ratio,Ratio,Ratio,Base,Base,Base,Penalties,Penalties")
			{
				MaxChartByColumn = true,
				MultiColumnOK = true,
				NumberStyle = ZNumberStyle.Plain
			};

			foreach (var game in games)
			{
				var gameTotal = new GamePlayer();

				foreach (var player in game.SortedAllPlayers())
				{

					Console.WriteLine("EverythingReport Player: " + player.ToString());
					var playerRow = new ZRow();

					Color color = player.Colour.ToColor();
					playerRow.AddCell(new ZCell(league.LeaguePlayer(player) == null ? player.PlayerId : league.LeaguePlayer(player).Name))
						.Hyper = league.LeaguePlayer(player) != null ? PlayerHyper(league.LeagueTeam(player), league.LeaguePlayer(player)) : null;
					playerRow.Add(new ZCell(player.Pack));
					playerRow.Add(new ZCell(league.GameTeamFromPlayer(player) == null ? " " : league.LeagueTeam(league.GameTeamFromPlayer(player)).Name));
					playerRow.Add(new ZCell(player.Rank));

					FillDetails(playerRow, player, color, (double)game.TotalScore() / game.Players().Count);

					gameTotal.Add(player);

					report.Rows.Add(playerRow);
				}

				var gameRow = new ZRow
				{
					new ZCell("", Color.LightGray),
					new ZCell("", Color.LightGray),
					new ZCell(game.LongTitle(), Color.LightGray),
					new ZCell()
				};

				FillDetails(gameRow, gameTotal, Color.Empty, game.TotalScore());

				report.Rows.Add(gameRow);
			}

			return report;
		}

		/// <summary>Fixtures. Each row is a team. Each column is a game.</summary>
		public static ZoomReport FixtureGrid(Fixture fixture)
		{
			bool multiDay = fixture.Games.Count > 1 && fixture.Games.First().Time.Date < fixture.Games.Last().Time.Date;

			ZoomReport report = new ZoomReport(fixture.Title, "Team", "left")
			{
				CssClass = "fixturegrid"
			};

			// Create a row for each team, with team name at left.
			foreach (var ft in fixture.Teams)
			{
				var row = new ZRow();
				var teamCell = new ZCell(ft.Name)
				{
					Hyper = "?team=" + ft.TeamId.ToString(CultureInfo.InvariantCulture)
				};
				row.Add(teamCell);
				report.Rows.Add(row);
			}

			foreach (var fg in fixture.Games)
			{
				// Create a column for each game.
				var column = report.AddColumn(new ZColumn(fg.Time.ToShortTimeString(), ZAlignment.Center));
				if (multiDay)
					column.GroupHeading = fg.Time.ToLongDateString();

				// Add cells for this game, to this column.
				for (int i = 0; i < fixture.Teams.Count; i++)
				{
					var ft = fixture.Teams[i];
					ZCell cell;

					if (fg.Teams.ContainsKey(ft))
						cell = new ZCell(fg.Teams[ft].ToChar().ToString(), fg.Teams[fixture.Teams[i]].ToColor());
					else
						cell = new ZCell();

					cell.CssClass = "t" + ft.TeamId.ToString(CultureInfo.InvariantCulture) +
						String.Concat(fg.Teams.Keys.Select(k => k.TeamId == ft.TeamId ? "" : " t" + k.TeamId.ToString(CultureInfo.InvariantCulture)));

					report.Rows[i].Add(cell);
				}
			}

			// Add one final column for the team name again.
			report.AddColumn(new ZColumn("Team", ZAlignment.Left));
			for (int i = 0; i < fixture.Teams.Count; i++)
			{
				var ft = fixture.Teams[i];
				var teamCell = new ZCell(ft.Name)
				{
					Hyper = "?team=" + ft.TeamId.ToString(CultureInfo.InvariantCulture)
				};
				report.Rows[i].Add(teamCell);
			}

			return report;
		}

		private enum Found { None, One, MoreThanOne }
		private class FoundColour { public Found Found; public Colour Colour; }

		/// <summary>Fixtures. Each row is a game. CSS stuff is consumed by Javascript added in WebOutput.cs' ReportPages.FixturePage.</summary>
		public static ZoomReport FixtureList(Fixture fixture, League league)
		{
			bool hasMultipleDates = fixture.Games.Count > 1 && fixture.Games.First().Time.Date < fixture.Games.Last().Time.Date;

			ZoomReport report = new ZoomReport(fixture.Title, "Time", "left")
			{
				CssClass = "fixturelist",
				MultiColumnOK = true
			};

			var match = new Dictionary<FixtureGame, Game>();
			foreach (Game game in league.Games(false))
			{
				var fg = fixture.BestMatch(game, out double score);
				if (score > 0.5 && !match.ContainsKey(fg))
					match.Add(fg, game);
			}

			int maxTeams = fixture.Games.Count == 0 ? 0 : fixture.Games.Max(x => x.Teams.Count());

			var columnColours = new List<FoundColour>();
			for (int i = 0; i < maxTeams; i++)
			{
				report.AddColumn(new ZColumn("Team", ZAlignment.Left));
				columnColours.Add(new FoundColour());
			}

			foreach (var fg in fixture.Games)
			{
				ZRow row = new ZRow();

				ZCell timeCell = new ZCell(fg.Time.ToString(hasMultipleDates ? "dd/MM/yyyy hh:mm tt" : "hh:mm tt"))
				{
					CssClass = "time"
				};
				if (match.ContainsKey(fg))
					timeCell.Hyper = GameHyper(match[fg]);
				row.Add(timeCell);

				var gameByColour = fg.Teams.OrderBy(t => t.Value).ThenBy(t => t.Key.Name).ToList();
				for (int t = 0; t < gameByColour.Count(); t++)
				{
					var kv = gameByColour[t];

					ZCell teamCell = new ZCell(kv.Key.Name, kv.Value.ToColor())
					{
						Hyper = "?team=" + kv.Key.TeamId.ToString(CultureInfo.InvariantCulture)
					};
					row.Add(teamCell);

					if (columnColours[t].Found == Found.None)
					{
						columnColours[t].Found = Found.One;
						columnColours[t].Colour = kv.Value;
					}
					else if (columnColours[t].Found == Found.One && columnColours[t].Colour != kv.Value)
						columnColours[t].Found = Found.MoreThanOne;
				}

				row.CssClass = String.Concat(fg.Teams.Keys.Select(k => " t" + k.TeamId.ToString(CultureInfo.InvariantCulture)));

				report.Rows.Add(row);
			}

			for (int i = 0; i < maxTeams; i++)
				if (columnColours[i].Found == Found.One && columnColours[i].Colour != Colour.None)
					report.Columns[i + 1].Text = columnColours[i].Colour.ToString();

			return report;
		}

		public static ZoomReport FixtureCombined(Fixture fixture, League league)
		{
			bool multiDay = fixture.Games.Count > 1 && fixture.Games.First().Time.Date < fixture.Games.Last().Time.Date;

			ZoomReport report = new ZoomReport(fixture.Title, "Time", "left")
			{
				CssClass = "fixturelist",
				MultiColumnOK = true
			};

			//list

			var match = new Dictionary<FixtureGame, Game>();
			foreach (Game game in league.Games(false))
			{
				var fg = fixture.BestMatch(game, out double score);
				if (score > 0.5 && !match.ContainsKey(fg))
					match.Add(fg, game);
			}

			int maxTeams = fixture.Games.Count == 0 ? 0 : fixture.Games.Max(x => x.Teams.Count());
			var colours = fixture.Games.SelectMany(fg => fg.Teams.Values).Distinct().OrderBy(c => c).ToList();

			foreach (var colour in colours)
				report.AddColumn(new ZColumn(colour.ToString(), ZAlignment.Left));

			FixtureTeams sortedTeams = new FixtureTeams();

			foreach (var fg in fixture.Games)
			{
				ZRow row = new ZRow();

				ZCell timeCell = new ZCell(fg.Time.ToString(multiDay ? "dd/MM/yyyy hh:mm tt" : "hh:mm tt"))
				{
					CssClass = "time"
				};
				if (match.ContainsKey(fg))
					timeCell.Hyper = GameHyper(match[fg]);
				row.Add(timeCell);

				foreach (var colour in colours)
				{
					var kv = fg.Teams.FirstOrDefault(d => d.Value == colour);
					if (kv.Key == null)
						row.Add(new ZCell());
					else
					{
						ZCell teamCell = new ZCell(kv.Key.Name, kv.Value.ToColor())
						{
							Hyper = "?team=" + kv.Key.TeamId.ToString(CultureInfo.InvariantCulture)
						};

						row.Add(teamCell);
					}

					if (fg.Teams.LastOrDefault().Key == kv.Key)
						sortedTeams.Add(kv.Key);
				}

				row.CssClass = String.Concat(fg.Teams.Keys.Select(k => " t" + k.TeamId.ToString(CultureInfo.InvariantCulture)));

				report.Rows.Add(row);
			}

			// grid

			foreach (var fg in fixture.Games)
			{
				// Create a column for each game.
				var column = report.AddColumn(new ZColumn(fg.Time.ToShortTimeString(), ZAlignment.Center));
				if (multiDay)
					column.GroupHeading = fg.Time.ToLongDateString();

				// Add cells for this game, to this column.
				for (int i = 0; i < sortedTeams.Count; i++)
				{
					var ft = sortedTeams[i];
					if (sortedTeams.IndexOf(ft) == i)  // Only show each team's games once.
					{
						ZCell cell;

						if (ft != null && fg.Teams.ContainsKey(ft))
							cell = new ZCell(fg.Teams[ft].ToChar().ToString(), fg.Teams[sortedTeams[i]].ToColor());
						else
							cell = new ZCell();

						if (ft != null)
							cell.CssClass = "t" + ft.TeamId.ToString(CultureInfo.InvariantCulture) +
								String.Concat(fg.Teams.Keys.Select(k => k.TeamId == ft.TeamId ? "" : " t" + k.TeamId.ToString(CultureInfo.InvariantCulture)));

						report.Rows[i].Add(cell);
					}
				}
			}

			return report;
		}

		/// <summary> Build a grid of games. One team per row; one game per column.
		public static ZoomReport GamesGrid(League league, List<Game> games, ReportTemplate rt)
		{
			bool ignorePoints = rt.FindSetting("ignorePoints") >= 0;
			bool hasHits = rt.FindSetting("showHits") >= 0;
			bool isDecimal = rt.FindSetting("isDecimal") >= 0;
			ZoomReport report = new ZoomReport("", "Rank,Team", "center,left");
			report.Columns[0].Rotate = true;

			DateTime thisgametime = DateTime.MinValue;
			// Create columns.
			foreach (Game game in games)
			{
				thisgametime = game.Time;
				ZColumn column = new ZColumn(
					game.Time.Date < thisgametime.Date ?
					game.Time.ToShortDateString() + " " + game.Time.ToShortTimeString() :
					game.Time.ToShortTimeString(),
					ZAlignment.Integer)
				{
					GroupHeading = game.Title,
					Hyper = GameHyper(game, rt),
					Tag = game
				};
				report.AddColumn(column);

				if (hasHits)
				{
					column = new ZColumn("Hits")
					{
						GroupHeading = game.Title,
						Tag = game
					};
					report.AddColumn(column);
				}

				if (league.IsPoints(games) && !ignorePoints)
				{
					column = new ZColumn("Points")
					{
						GroupHeading = game.Title,
						Tag = game,
						Rotate = true
					};
					report.AddColumn(column);
				}
			}

			int averageCol = report.Columns.Count();
			int hitsCol = averageCol + 1;
			int pointsCol = averageCol + 1;
			if (rt.ReportType == ReportType.GameGrid)
			{
				report.AddColumn(new ZColumn("Average"));
				if (hasHits)
				{
					report.AddColumn(new ZColumn("Hits"));
					hitsCol = report.Columns.Count() - 1;

				}
				if (league.IsPoints(games) && !ignorePoints)
				{
					report.AddColumn(new ZColumn("Points") { Rotate = true });
					pointsCol = report.Columns.Count() - 1;
				}

				if (rt.Drops != null && (rt.Drops.DropWorst(100) > 0 || rt.Drops.DropBest(100) > 0))
					report.AddColumn(new ZColumn("Dropped", ZAlignment.Integer) { Rotate = true });
			}

			// Add a row for each team, with a cell for each game.
			foreach (LeagueTeam leagueTeam in league.Teams())
			{
				List<double> scoresList = new List<double>();
				List<double> pointsList = new List<double>();
				List<double> hitsList = new List<double>();

				ZRow row = new ZRow
				{
					new ZCell(0, ChartType.None, "N0"), // Temporary blank rank.
					TeamCell(leagueTeam)
				};

				// Add a cell for each game for this team. If the team is not in this game, add a blank.
				foreach (Game game in games)
				{
					GameTeam gameTeam = game.Teams.Find(x => league.LeagueTeam(x) == leagueTeam);
					if (gameTeam == null)
					{
						row.Add(new ZCell());
						if (hasHits)
							row.Add(new ZCell());
						if (league.IsPoints(games) && !ignorePoints)
							row.Add(new ZCell());
					}
					else
					{
						row.Add(new ZCell(gameTeam.Score, ChartType.Bar, "N0", gameTeam.Colour.ToColor()));
						if (hasHits)
						{
							row.Add(new ZCell(gameTeam.GetHitsBy(), ChartType.None, "", gameTeam.Colour.ToColor()));
							hitsList.Add(gameTeam.GetHitsBy());
						}
						if (league.IsPoints(games) && !ignorePoints)
							row.Add(new ZCell(gameTeam.Points, ChartType.None, "", gameTeam.Colour.ToColor()));
						scoresList.Add(gameTeam.Score);
						pointsList.Add(gameTeam.Points);
					}
				}  // foreach gameTeam

				if (scoresList.Any())
				{
					if (rt.ReportType == ReportType.GameGrid || rt.ReportType == ReportType.GameGridCondensed)
						AddAverageAndDrops(league, row, rt.Drops, scoresList, pointsList, hitsList, isDecimal);

					report.Rows.Add(row);
				}
			}  // foreach leagueTeam

			SortGridReport(league, report, rt, games, averageCol, pointsCol, false, hitsCol, ignorePoints);

			if (rt.ReportType == ReportType.AscensionGrid)
			{
				report.Colors.OddColor = default;

				var lastAscensionGameTime = games.Any() ? games.Last().Time : DateTime.MaxValue;
				var laterGames = league.Games().Where(g => g.Time > lastAscensionGameTime).ToList();
				var laterTeamIds = laterGames.SelectMany(g => g.Teams.Select(gt => gt.TeamId)).Distinct();
				if (laterTeamIds.Any())
					report.AddColumn(new ZColumn());

				var gray = Color.FromArgb(64, Color.Gray);
				var lastGame = new List<int>();  // For each row (i.e. for each team), the last non-blank cell's index (i.e. their last game).
				for (int row = 0; row < report.Rows.Count; row++)
				{
					if (report.Rows[row][2].Empty())
						report.Columns[2].AddArrow(row, 5, gray, true);  // Starting arrows, from team name to team's first game.

					// Find this team's last game.
					if (laterTeamIds.Contains(((LeagueTeam)report.Rows[row][1].Tag).TeamId))
						lastGame.Add(int.MaxValue);
					else
						for (int col = Math.Min(averageCol, report.Rows[row].Count()) - 1; col >= 0; col--)
							if (col >= 0 && !report.Rows[row][col].Empty())
							{
								lastGame.Add(col);
								break;
							}
				}

				var groups = lastGame.GroupBy(x => x);
				int teamsEliminatedPerEliminationGame = (int)Math.Round(groups.Average(g => g.Count()));  // In games which are teams' last games, how many teams are eliminated?

				// Guess how many tracks are used, and create a list of colours for arrows leading out of each game. Don't use any colours that are used for teams.
				List<Colour> colours = new List<Colour>() { Colour.Red, Colour.Blue, Colour.Green, Colour.Yellow, Colour.Pink, Colour.Cyan, Colour.Orange, Colour.Purple };  // This array has the hardest to distinguish colours last, so they get used the least.
				var coloursUsed = games.SelectMany(g => g.Teams.Select(t => t.Colour)).Distinct();
				var unusedColours = colours.Where(c => !coloursUsed.Contains(c)).ToList();
				int numTracks = (int)Math.Ceiling(1.0 * games.Count * teamsEliminatedPerEliminationGame / report.Rows.Count);
				if (unusedColours.Count < numTracks)
					unusedColours = colours;
				var arrowColors = unusedColours.Take(numTracks).Select(c => Color.FromArgb(128, c.ToDarkColor())).ToList();

				var tracks = Enumerable.Repeat(0, report.Rows.Count).ToList();  // What track is each team currently on? All start on track 0, the top track.

				for (int col = 3; col < report.Columns.Count; col++)  // For each column after the first game,
				{
					var playedlastGame = new List<int>();
					int track = int.MaxValue;
					bool foundFull = false;
					bool foundEmpty = false;  // If all the non-empty cells in the column immediately to the left are paired with non-empty cells in this column, then this is not a place to draw arrows: this is the victory points column following a score column, or this is the next game in an n-game series, etc.
					for (int r = 0; r < report.Rows.Count; r++)
					{
						var row = report.Rows[r];
						if (!row[col - 1].Empty())  // find cells where the cell immediately to the left is full,
						{
							bool full = row.Valid(col) && !row[col].Empty();
							foundFull |= full;
							foundEmpty |= !full;
							playedlastGame.Add(r);
						}
					}

					if (foundEmpty)  // and a cell is empty, ...
					{
						track = playedlastGame.Min(r => tracks[r]);  // "What track is this game?" is the same question as "What's the lowest track number of any team in this game?".

						if (foundFull)  // Some of the cells we want to put arrows in are already filled (probably because back-to-back games)
						{
							report.InsertColumn(col).GroupHeading = report.Columns[col - 1].GroupHeading;  // so insert a column to contain the arrows.
							for (int i = 0; i < lastGame.Count; i++)
								if (lastGame[i] < int.MaxValue && col <= lastGame[i])
									lastGame[i]++;
						}

						foreach (var r in playedlastGame)  // ... and put the left end of an arrow there, and set it to extend to the right.
						{
							var row = report.Rows[r];
							if (col <= lastGame[r])
								if (!row.Valid(col) || row[col].Empty())
									report.Columns[col].AddArrow(r, 5, arrowColors[track % arrowColors.Count], true);

							tracks[r] = track + 1;
						}
					}
				}
			}

			if (rt.Settings.Contains("Description"))
				report.Description = "This is a grid of games. Each row in the table is one team. Each column is one game.";
			FinishReport(report, games, rt);

			return report;
		}

		/// <summary> Build a list of games. One team per row.</summary>
		public static ZoomReport GamesGridCondensed(League league, List<Game> games, ReportTemplate rt)
		{
			bool isDecimal = rt.FindSetting("isDecimal") >= 0;
			ZoomReport report = new ZoomReport("", "Rank,Team", "center,left");
			report.Columns[0].Rotate = true;

			DateTime newTo = rt.To ?? DateTime.MaxValue;
			List<string> titles = games.Select(x => x.Title).Distinct().ToList();
			var titleCount = new Dictionary<string, int>();

			// Find the number of columns we need for each title -- this is the maximum number of games any single team has played with that title. 
			foreach (string gameTitle in titles)
			{
				// select max(count(team_id)) from (select game_id, team_id from games join teams where game.title = title)
				int maxCount = 0;
				foreach (var team in league.Teams())
					maxCount = Math.Max(maxCount, games.FindAll(x => x.Title == gameTitle && x.Teams.Exists(y => league.LeagueTeam(y) == team)).Count);

				if (gameTitle != null)
					titleCount.Add(gameTitle, maxCount);
				else if (titles.Count == 1)
					titleCount.Add("", maxCount);
			}

			// Figure out if this set of games ends in a finals series. It's a finals series if all the teams in the last game are in the second-last game, all the teams in the second-last are in the third-last, etc.
			var finals = titles.Count == 1 ? Finals(games) : new List<Game>();

			// Create columns.
			foreach (var tc in titleCount)
				for (int i = 0; i < tc.Value; i++)
				{
					report.AddColumn(new ZColumn("Time") { GroupHeading = tc.Key });
					report.AddColumn(new ZColumn("Score", ZAlignment.Right) { GroupHeading = tc.Key });
					report.AddColumn(new ZColumn(league.IsPoints() ? "Points" : "Rank", ZAlignment.Right) { GroupHeading = tc.Key, Rotate = true });
				}

			int averageCol = report.Columns.Count();
			int pointsCol = averageCol + 1;
			if (rt.ReportType == ReportType.GameGridCondensed)
			{
				report.AddColumn(new ZColumn("Average"));
				if (league.IsPoints())
				{
					report.AddColumn(new ZColumn("Points") { Rotate = true });
					pointsCol = report.Columns.Count() - 1;
				}

				if (rt.Drops != null && (rt.Drops.DropWorst(100) > 0 || rt.Drops.DropBest(100) > 0))
					report.AddColumn(new ZColumn("Dropped", ZAlignment.Integer) { Rotate = true });
			}

			// Add a row for each team.
			foreach (LeagueTeam leagueTeam in league.Teams())
			{
				var scoresList = new List<double>();
				var pointsList = new List<double>();

				ZRow row = new ZRow
				{
					new ZCell(0, ChartType.None, "N0"),  // Temporary blank rank.
					TeamCell(leagueTeam)
				};

				int col = 2;
				while (col < averageCol)
				{
					string gameTitle = report.Columns[col].GroupHeading;
					// Add a cell for each game for this team.
					foreach (Game game in games.Where(x => x.Title == gameTitle || x.Title == null && gameTitle == ""))
					{
						GameTeam gameTeam = game.Teams.Find(x => league.LeagueTeam(x) == leagueTeam);
						if (gameTeam != null)
						{
							row.Add(new ZCell(game.Time.ToShortTimeString())
							{
								Hyper = GameHyper(game, rt)
							}
							);
							row.Add(new ZCell(gameTeam.Score, ChartType.Bar, "N0", gameTeam.Colour.ToColor()));
							row.Add(new ZCell(league.IsPoints() ? gameTeam.Points : game.Teams.IndexOf(gameTeam) + 1, ChartType.None, "",
												gameTeam.Colour.ToColor()));
							scoresList.Add(gameTeam.Score);
							pointsList.Add(gameTeam.Points);
							col += 3;
						}
					}  // foreach game in title

					// Fill in blanks to the end of this title.
					int finalsGames = finals.Count(g => g.Teams.Any(t => t.TeamId == leagueTeam.TeamId));
					if (finals.Count > 1 && finalsGames > 0)
					{
						int insertAt = col - finalsGames * 3;
						while (col < report.Columns.Count + (finalsGames - finals.Count) * 3)
						{
							row.Insert(insertAt, new ZCell());
							row.Insert(insertAt, new ZCell());
							row.Insert(insertAt, new ZCell());
							col += 3;
						}
					}

					while (col < report.Columns.Count && report.Columns[col].GroupHeading == gameTitle)
					{
						row.Add(new ZCell());
						row.Add(new ZCell());
						row.Add(new ZCell());
						col += 3;
					}
				}

				if (scoresList.Any())
				{
					if (rt.ReportType == ReportType.GameGridCondensed)
						AddAverageAndDrops(league, row, rt.Drops, scoresList, pointsList, isDecimal);

					report.Rows.Add(row);
				}
			}  // foreach leagueTeam

			SortGridReport(league, report, rt, games, averageCol, pointsCol, !league.IsPoints());
			if (rt.Settings.Contains("Description"))
				report.Description = "This is a grid of games. Each row in the table is one team.";
			FinishReport(report, games, rt);

			return report;
		}

		/// <summary>Build a list of games. One game per row.</summary>
		public static ZoomReport GamesList(League league, List<Game> games, ReportTemplate rt)
		{
			bool hasHits = rt.FindSetting("showHits") >= 0;

			ZoomReport report = new ZoomReport(ReportTitle("Games", league, rt), "Game", "right")
			{
				MultiColumnOK = true
			};

			report.Colors.OddColor = default;

			int thisgame = 0;

			int mostTeams = games.Count == 0 ? 0 : games.Max(g => g.Teams.Count);

			while (thisgame < games.Count)  // loop through each game, and create a row for it
			{
				Game game = games[thisgame];
				if (thisgame == 0 || (games[thisgame - 1].Time.Date < game.Time.Date))  // We've crossed a date boundary, so
					report.AddRow(new ZRow()).Add(new ZCell(game.Time.ToShortDateString()));  // Create a row to show the new date.

				ZRow row = report.AddRow(new ZRow());

				ZCell dateCell = new ZCell(game.ShortTitle())
				{
					Hyper = GameHyper(game, rt)
				};
				row.Add(dateCell);

				foreach (GameTeam gameTeam in game.Teams)
				{
					ZCell teamCell = new ZCell(league.LeagueTeam(gameTeam) == null ? "Team ?" : league.LeagueTeam(gameTeam).Name,
											   gameTeam.Colour.ToColor())
					{
						Hyper = "team" + (gameTeam.TeamId ?? -1).ToString("D2", CultureInfo.InvariantCulture) + ".html"
					};  // team name
					row.Add(teamCell);
					ZCell scoreCell = new ZCell(gameTeam.Score, ChartType.Bar, "N0", gameTeam.Colour.ToColor());

					row.Add(scoreCell);
					teamCell.ChartCell = scoreCell;
					scoreCell.ChartCell = scoreCell;
					if (hasHits)
					{
						ZCell hitsCell = new ZCell(gameTeam.GetHitsBy(), ChartType.Bar, "N0", gameTeam.Colour.ToColor());
						row.Add(hitsCell);
						hitsCell.ChartCell = hitsCell;
					}
					if (league.IsPoints())  // there are victory points for this league
					{
						if (game.IsPoints())
							row.Add(new ZCell(gameTeam.Points, ChartType.None, "", gameTeam.Colour.ToColor()));
						else
							row.Add(new ZCell());  // This whole game has no victory points, so don't show any.
						row.Last().ChartCell = scoreCell;
					}
					else
						row.Add(new ZCell());
				}  // foreach gameTeam

				if (league.VictoryPointsHighScore != 0 && game.Players().Any() && league.LeaguePlayer(game.SortedPlayers().First()) != null)  // there is a highscore entry at the end of each row
				{
					for (int i = game.Teams.Count; i < mostTeams; i++)
					{
						row.Add(new ZCell());
						row.Add(new ZCell());
						row.Add(new ZCell());
					}

					var highPlayer = game.SortedPlayers().First();

					row.Add(new ZCell());
					Color highScoreColor = Color.Empty;
					foreach (GameTeam gameTeam in game.Teams)
						if (gameTeam.TeamId == highPlayer.TeamId)
							highScoreColor = gameTeam.Colour.ToColor();

					row.Add(new ZCell(league.LeaguePlayer(highPlayer).Name, highScoreColor));
					row.Add(new ZCell(highPlayer.Score, ChartType.Bar, "N0", highScoreColor));
					row[row.Count - 2].ChartCell = row.Last();
					row.Last().ChartCell = row.Last();
				}

				thisgame++;
			}  // while date/time <= Too

			if (games.Any() && games.First().Time.Date == games.Last().Time.Date)
				report.Rows.RemoveAt(0);  // The first entry in rows is a date line; since there's only one date for the whole report, we can delete it.

			for (int i = 0; i < mostTeams; i++)  // set up the Headings text, to cater for however many columns the report has turned out to be
			{
				report.AddColumn(new ZColumn("Team", ZAlignment.Left));
				report.AddColumn(new ZColumn("Score", ZAlignment.Right) { Rotate = league.IsPoints() });
				if (hasHits)
					report.AddColumn(new ZColumn("Hits", ZAlignment.Right) { Rotate = league.IsPoints() });
				if (league.IsPoints())  // there are victory points for this league
					report.AddColumn(new ZColumn("Points", ZAlignment.Right) { Rotate = true });
				else
					report.AddColumn(new ZColumn(""));
			}

			if (league.VictoryPointsHighScore != 0)  // set up Headings text to show the highscoring player
			{
				report.AddColumn(new ZColumn("", ZAlignment.Right));
				report.AddColumn(new ZColumn("Best player", ZAlignment.Right));
				report.AddColumn(new ZColumn("Score", ZAlignment.Right));
			}

			if (rt.Settings.Contains("Description"))
			{
				report.Description = "This is a list of games. Each row in the table is one game. Across each row, you see the teams that were in that game (with the team that placed first listed first, and so on), and the score for each team.";

				if (league.VictoryPointsHighScore != 0)
					report.Description += " At the end of each row, you see the high-scoring player for that game, and their score.";
			}

			FinishReport(report, games, rt);
			return report;
		}

		/// <summary>Build a report showing games. Each game fills several rows: one row for team scores, followed by rows for player scores, in the same column as their team.</summary>
		public static ZoomReport DetailedGamesList(League league, List<Game> games, ReportTemplate rt)
		{
			bool hasHits = rt.FindSetting("showHits") >= 0;
			bool showZeroed = rt.FindSetting("showZeroed") >= 0;
			ZoomReport report = new ZoomReport("", "Game", "right")
			{
				MultiColumnOK = true
			};

			int thisgame = 0;

			int mostTeams = games.Count == 0 ? 0 : games.Max(g => g.Teams.Count);

			while (thisgame < games.Count)  // loop through each game, and create a row for it
			{
				Game game = games[thisgame];
				if (thisgame == 0 || (games[thisgame - 1].Time.Date < game.Time.Date))  // We've crossed a date boundary, so
					report.AddRow(new ZRow()).Add(new ZCell(game.Time.ToShortDateString()) { Color = report.Colors.OddColor });  // Create a row to show the new date.

				ZRow teamsRow = report.AddRow(new ZRow() { Color = report.Colors.OddColor });

				ZCell dateCell = new ZCell(game.ShortTitle())
				{
					Hyper = GameHyper(game, rt)
				};
				teamsRow.Add(dateCell);

				int largestTeam = game.Teams.Max(gt => gt.Players.Count);

				// Add team names and team scores.
				foreach (GameTeam gameTeam in game.Teams)
				{
					var leagueTeam = league.LeagueTeam(gameTeam);

					ZCell teamCell = new ZCell(leagueTeam == null ? "Team ?" : leagueTeam.Name, gameTeam.Colour.ToColor())
					{
						Hyper = TeamHyper(leagueTeam)
					};  // team name
					teamsRow.Add(teamCell);
					ZCell scoreCell = new ZCell(gameTeam.Score, ChartType.Bar, "N0", gameTeam.Colour.ToColor());
					teamsRow.Add(scoreCell);
					teamCell.ChartCell = scoreCell;
					scoreCell.ChartCell = scoreCell;
					if (showZeroed)
					{
						ZCell zeroedCell = new ZCell(gameTeam.GetZeroedScore(), ChartType.Bar, "N0", gameTeam.Colour.ToColor());
						teamsRow.Add(zeroedCell);
						zeroedCell.ChartCell = zeroedCell;
					}
					if (hasHits)
					{
						ZCell hitsCell = new ZCell(gameTeam.GetHitsBy(), ChartType.Bar, "N0", gameTeam.Colour.ToColor());
						teamsRow.Add(hitsCell);
						hitsCell.ChartCell = hitsCell;
					}
					if (league.IsPoints())  // there are victory points for this league
					{
						if (game.IsPoints())
							teamsRow.Add(new ZCell(gameTeam.Points, ChartType.None, "", gameTeam.Colour.ToColor()));
						else
							teamsRow.Add(new ZCell());  // This whole game has no victory points, so don't show any.
						teamsRow.Last().ChartCell = scoreCell;
					}
					else
						teamsRow.Add(new ZCell());
				}  // foreach gameTeam

				int currentPlayer = 0;
				var maxScore = game.Teams.Max(t => t.Players.Max(p => p.Score));

				// Add player aliases and player scores.
				while (currentPlayer < largestTeam)
				{
					ZRow playersRow = report.AddRow(new ZRow());

					foreach (GameTeam gameTeam in game.Teams)
					{
						if (currentPlayer < gameTeam.Players.Count())
						{
							playersRow.Add(new ZCell());
							GamePlayer player = gameTeam.Players[currentPlayer];
							ZCell aliasCell = new ZCell(league.LeaguePlayer(player) == null ? "Player ?" : league.LeaguePlayer(player).Name, gameTeam.Colour.ToColor());
							playersRow.Add(aliasCell);

							ZCell scoreCell = new ZCell(player.Score, ChartType.Bar, "N0", gameTeam.Colour.ToColor())
							{
								Tag = maxScore
							};
							if (league.VictoryPointsHighScore != 0 && player.Score == maxScore)
								scoreCell.Border = Color.Black;

							playersRow.Add(scoreCell);
							if (showZeroed)
							{
								ZCell zeroedCell = new ZCell(player.GetZeroedScore(), ChartType.Bar, "N0", gameTeam.Colour.ToColor());
								playersRow.Add(zeroedCell);
							}
							if (hasHits)
							{
								ZCell hitsCell = new ZCell(player.HitsBy, ChartType.Bar, "N0", gameTeam.Colour.ToColor());
								playersRow.Add(hitsCell);
							}
						}
						else
						{
							playersRow.Add(new ZCell());
							playersRow.Add(new ZCell("", gameTeam.Colour.ToColor()));
							playersRow.Add(new ZCell("", gameTeam.Colour.ToColor()));
							if (hasHits)
								playersRow.Add(new ZCell("", gameTeam.Colour.ToColor()));
							if (showZeroed)
								playersRow.Add(new ZCell("", gameTeam.Colour.ToColor()));
						}
					}

					currentPlayer++;
				}

				if (league.VictoryPointsHighScore != 0 && game.Players().Any() && league.LeaguePlayer(game.SortedPlayers().First()) != null)  // there is a highscore entry at the end of each row
				{
					// Add blank cells as necessary to fill to the end of the regular part of the row.
					for (int i = game.Teams.Count; i < mostTeams; i++)
					{
						teamsRow.Add(new ZCell());
						teamsRow.Add(new ZCell());
						teamsRow.Add(new ZCell());
					}

					var highPlayer = game.SortedPlayers().First();

					teamsRow.Add(new ZCell());
					Color highScoreColor = Color.Empty;
					foreach (GameTeam gameTeam in game.Teams)
						if (gameTeam.TeamId == highPlayer.TeamId)
							highScoreColor = gameTeam.Colour.ToColor();

					teamsRow.Add(new ZCell(league.LeaguePlayer(highPlayer).Name, highScoreColor));
					teamsRow.Add(new ZCell(highPlayer.Score, ChartType.Bar, "N0", highScoreColor) { Tag = maxScore });

					teamsRow[teamsRow.Count - 2].ChartCell = teamsRow.Last();
					teamsRow.Last().ChartCell = teamsRow.Last();
				}

				thisgame++;
			}  // while date/time <= Too

			if (games.Any() && games.First().Time.Date == games.Last().Time.Date)
				report.Rows.RemoveAt(0);  // The first entry in rows is a date line; since there's only one date for the whole report, we can delete it.
			report.Title = (ReportTitle("Games", league, rt));

			for (int i = 0; i < mostTeams; i++)  // set up the Headings text, to cater for however many columns the report has turned out to be
			{
				report.AddColumn(new ZColumn("Team", ZAlignment.Left));
				report.AddColumn(new ZColumn("Score", ZAlignment.Right));
				if (hasHits)
					report.AddColumn(new ZColumn("Hits", ZAlignment.Right));
				if (showZeroed)
					report.AddColumn(new ZColumn("Non-Zeroed", ZAlignment.Right));
				if (league.IsPoints())  // there are victory points for this league
					report.AddColumn(new ZColumn("Points", ZAlignment.Right) { Rotate = true });
				else
					report.AddColumn(new ZColumn(""));
			}

			if (league.VictoryPointsHighScore != 0)  // set up Headings text to show the highscoring player
			{
				report.AddColumn(new ZColumn("", ZAlignment.Right));
				report.AddColumn(new ZColumn("Best player", ZAlignment.Right));
				report.AddColumn(new ZColumn("Score", ZAlignment.Right));
			}

			report.CalculateFill = delegate (ZRow row, int col, double chartMin, double chartMax, ref double? fill)
			{
				if (row[col].Tag is double maxScore)
					fill = row[col].Number / maxScore;
			};

			report.Colors.OddColor = default;

			if (rt.Settings.Contains("Description"))
			{
				report.Description = "This is a list of detailed games. Each row in the table is one game. Across each row, you see the teams that were in that game (with the team that placed first listed first, and so on), and the score for each team. Under each team is a list of players on the team and what they scored in the game";

				if (league.VictoryPointsHighScore != 0)
					report.Description += " At the end of each row, you see the high-scoring player for that game, and their score.";
			}

			FinishReport(report, games, rt);
			return report;
		}

		/// <summary>Show hyperlinks to games. One row per day; one game per cell.</summary>
		public static ZoomReport GamesToc(IEnumerable<Game> games, ReportTemplate rt)
		{
			ZoomReport report = new ZoomReport("Table of Contents: Games");
			report.Columns.Add(new ZColumn("", ZAlignment.Right));

			var dates = games.Select(g => g.Time.Date).Distinct().ToList();
			var gameGroups = new List<List<Game>>(); // Groups of games. Games in a group will all be on the same day and have the same title. No group is empty.

			// Populate gameGroups.
			foreach (var date in dates)
			{
				var dayGames = games.Where(g => g.Time.Date == date);
				if (dayGames.Any())
				{
					var lastGame = dayGames.First();
					gameGroups.Add(new List<Game>());

					foreach (var game in dayGames)
					{
						if (lastGame.EndTime().AddHours(0.5) < game.Time || lastGame.Title != game.Title)  // If there's at least a 0.5 hour break between games, or the title has changed,
							gameGroups.Add(new List<Game>());  // it's time for a new group.

						gameGroups.Last().Add(game);
						lastGame = game;
					}
				}
			}

			foreach (var group in gameGroups)
			{
				int rows = (int)Math.Ceiling((decimal)group.Count / 16);  // If there are more than 16 games in this group, we want to spread the group over multiple rows.
				int gamesPerRow = (int)Math.Ceiling((decimal)group.Count / rows);
				int game = 0;
				for (int i = 0; i < rows; i++)
				{
					ZRow row = report.AddRow(new ZRow());
					if (string.IsNullOrEmpty(group.First().Title))  // No titles?
						row.Add(new ZCell(group.First().Time.Date.ToShortDateString()));  // Show the date.
					else
						row.Add(new ZCell(group.First().Title));  // Show the title.

					for (int j = 0; j < gamesPerRow; j++)
					{
						if (game >= group.Count)
							break;

						row.Add(new ZCell((group[game].Time.ToShortTimeString()).Trim())
						{
							Hyper = GameHyper(group[game], rt)
						}
						);

						game++;
					}
				}
			}

			int columns = report.Rows.Count == 0 ? 0 : report.Rows.Max(r => r.Count());
			for (; report.Columns.Count < columns;)
				report.AddColumn(new ZColumn(""));

			if (rt.Settings.Contains("Description"))
				report.Description = "This is a list of games. Each cell in the table is one game. Click the cell for details.";

			FinishReport(report, games, rt);
			return report;
		}

		/// <summary>List each team and their rank, several times over: once for each titled group of games.</summary>
		public static ZoomReport MultiLadder(League league, List<Game> games, ReportTemplate rt)
		{
			ChartType chartType = ChartTypeExtensions.ToChartType(rt.Setting("ChartType"));
			bool ratio = rt.Setting("OrderBy") == "score ratio";
			bool scaled = rt.FindSetting("OrderBy") > 0 && rt.Setting("OrderBy").StartsWith("scaled");

			ZoomReport report = new ZoomReport(ReportTitle("Team Ladders", league, rt), "Rank", "center")
			{
				MaxChartByColumn = true
			};
			report.Columns[0].Rotate = true;

			var groups = games.Select(g => g.Title).Distinct().ToList();
			var groupGames = new List<Game>();  // This list can accumulate games across multiple groups, if results are supposed to accumulate across multiple groups (e.g. as they do from Round Robin to Cascade).
			var teamColumns = new List<int>();  // List of indexes of columns that contain team names.

			var teamCount = league.Teams().Where(lt => games.Any(g => g.Teams.Any(gt => gt.TeamId == lt.TeamId))).Count();
			for (int i = 0; i < teamCount; i++)
				report.AddRow(new ZRow()).Add(new ZCell(i + 1));  // Rank

			List<TeamLadderEntry> previousLadder = null;
			string previousGroupName = "";
			ZColumn teamColumn = null;
			for (int group = 0; group < groups.Count(); group++)  // for each group of games
			{
				string groupName = groups[group]?.ToLower() ?? "";

				if ((groupName.Contains("final") && !groupName.Contains("semi")) || groupName.StartsWith("rep ") || groupName.Contains("repechage") || groupName.Contains("repêchage") ||
						previousGroupName.StartsWith("rep ") || previousGroupName.Contains("repechage") || previousGroupName.Contains("repêchage"))
					groupGames.Clear();  // Disregard previous results -- use only results from this round to rank.

				var thisGroupGames = games.Where(g => g.Title == groups[group]).ToList();
				var lastTimeInThisGroup = thisGroupGames.Max(g => g.Time);
				var futureTeamIds = games.Where(g => g.Time > lastTimeInThisGroup).SelectMany(g => g.Teams).Select(gt => gt.TeamId).Distinct();

				bool isPoints = league.IsPoints(thisGroupGames);
				int columnsThisGroup = isPoints ? 5 : 4;

				groupGames.AddRange(thisGroupGames);
				var maxPlays = thisGroupGames.SelectMany(g => g.Teams.Select(gt => gt.TeamId)).GroupBy(id => id).Max(g => g.Count());  // Greatest number of times any team plays in this round.

				teamColumn = report.AddColumn(new ZColumn("Team", ZAlignment.Left, groups[group]));
				teamColumns.Add(report.Columns.Count - 1);

				if (isPoints)
					report.AddColumn(new ZColumn("Points", ZAlignment.Right, groups[group]) { Rotate = true });

				if (groupName.Contains("semifinal") || groupName.Contains("semi final") ||
					groupName.Contains("ascension") || groupName.Contains("format ") || groupName.Contains("system ") || groupName.Contains("track"))
				{
					// Rank this round as an Ascension: teams that survive longer are ranked higher.

					report.AddColumn(new ZColumn("Placings", ZAlignment.Right, groups[group]));
					report.AddColumn(new ZColumn("Games", ZAlignment.Integer, groups[group]) { Rotate = true });
					report.AddColumn(new ZColumn());  // This column is for arrows.

					var ascension = GamesGrid(league, thisGroupGames, new ReportTemplate(ReportType.AscensionGrid, new string[] { }));

					// Find if there are any teams that topped the previous round but aren't in this round. If so, provide blanks for them (because they're skipping this round).
					int offset = 0;
					if (previousLadder != null)
						for (offset = 0; offset < previousLadder.Count; offset++)
							if (ascension.Rows.Exists(r => r[1].Tag == previousLadder[offset].Team))
								break;
					previousLadder = null;

					// For teams that are in this round, add cells for them.
					for (int team = 0; team < Math.Min(report.Rows.Count, ascension.Rows.Count); team++)
					{
						ZRow ascensionRow = ascension.Rows[team];
						ZRow row = report.Rows[team + offset];
						row.Force(report.Columns.Count - columnsThisGroup - 1);

						ZCell teamCell = row.AddCell(ascensionRow[1]);  // Team

						var placings = new List<string>();
						var teamId = league.LeagueTeam(teamCell.Text).TeamId;
						foreach (var game in thisGroupGames)
						{
							int rank = game.Teams.FindIndex(t => t.TeamId == teamId);
							if (rank > -1)
								placings.Add(Utility.Ordinate(rank + 1));
						}
						row.Add(new ZCell(string.Join(", ", placings.ToArray())));  // Placings

						row.Add(new ZCell(thisGroupGames.Count(g => g.Teams.Any(t => t.TeamId == teamId))));  // Games
						row.Add(new ZCell());  // Arrow

						MultiLadderArrow(report, teamCell, group, teamColumns, team + offset);
					}
				}
				else
				{
					// Rank this round based on score and/or victory points accumulated to date.

					report.AddColumn(new ZColumn(ratio ? "Score Ratio" : "Average Score", ZAlignment.Float, groups[group]));
					report.AddColumn(new ZColumn(maxPlays == 1 ? "Rank" : "Games", ZAlignment.Integer, groups[group]) { Rotate = true });
					report.AddColumn(new ZColumn());  // This column is for arrows.

					var ladder = Ladder(league, groupGames, rt, !isPoints);
					int rowIndex = 0;

					for (int t = 0; t < ladder.Count; t++)
					{
						var entry = ladder[t];
						var team = entry.Team;

						// Skip down past rows where the previous team in this row is _not_ in this round but _is_ in a future round, so as to leave room to draw that team's arrow.
						while (rowIndex < report.Rows.Count)
						{
							var previousTeam = (LeagueTeam)report.Rows[rowIndex].LastOrDefault(c => c.Tag != null)?.Tag;
							if (previousTeam == null || ladder.Any(tle => tle.Team == previousTeam) || !futureTeamIds.Any(id => id == previousTeam.TeamId))
								break;
							rowIndex++;
						}

						var row = report.Rows[rowIndex];
						row.Force(report.Columns.Count - columnsThisGroup - 1);

						var gamesPlayedThisGroup = league.Played(thisGroupGames, team).Count;
						if (gamesPlayedThisGroup > 0)
						{
							ZCell teamCell = row.AddCell(TeamCell(team));  // Team

							if (isPoints)
								row.Add(new ZCell(ladder[t].Points, chartType));  // Points

							ZCell scoreCell;
							if (entry.ScoreList.Count == 0)
								scoreCell = new ZCell("-");
							else
							{
								scoreCell = new ZCell(null, chartType)
								{
									Number = entry.ScoreList.Average(),
									NumberFormat = ratio ? "P1" : "N0"
								};

								if (ratio)
									scoreCell.Data.AddRange(entry.ScoreList.Select(x => x / entry.ScoreList.Average()));  // average game score ratio
								else
									scoreCell.Data.AddRange(entry.ScoreList);  // average game score
							}
							row.Add(scoreCell);  // Score

							if (maxPlays == 1 && league.Played(thisGroupGames, team).Any())
								row.Add(new ZCell(thisGroupGames.First(g => g.Teams.Any(gt => gt.TeamId == team.TeamId)).Teams.FindIndex(gt => gt.TeamId == team.TeamId) + 1));  // Rank
							else
								row.Add(BlankZero(gamesPlayedThisGroup));  // Games

							row.Add(new ZCell());  // Arrow

							MultiLadderArrow(report, teamCell, group, teamColumns, rowIndex);
						}
						rowIndex++;
					}
					previousLadder = ladder;
				}
				previousGroupName = groupName;
			}

			report.RemoveZeroColumns();

			int? topN = rt.SettingInt("ShowTopN");
			if (topN != null)
			{
				for (int i = report.Rows.Count - 1; i >= topN; i--)
					report.Rows.RemoveAt(i);

				foreach (var column in report.Columns)
					for (int i = column.Arrows.Count - 1; i > 0; i--)
						if (column.Arrows[i].From.Min(x => x.Row) > topN && column.Arrows[i].To.Min(x => x.Row) > topN)
							column.Arrows.RemoveAt(i);
			}

			if (rt.Settings.Contains("Description"))
			{
				report.Description = "This report shows each team's progress through the tournament. Between each of the " + groups.Count() +
					" rounds, follow a team's rise or fall by following their arrow(s). To see a team's final placing, look for the right-most mention of their name";
				int teamIndex = report.Columns.IndexOf(teamColumn);
				if (report.Rows[0].Valid(teamIndex))
					report.Description += "; e.g. " + report.Rows[0][teamIndex].Text + " placed 1st.";
			}

			return report;
		}

		static void MultiLadderArrow(ZoomReport report, ZCell teamCell, int group, List<int> teamColumns, int rank)
		{
			if (group > 0)
			{
				int previousRank = -1;
				int previousGroup = group - 1;

				while (previousGroup >= 0 && teamColumns[previousGroup] >= 0 && previousRank == -1)
				{
					previousRank = report.Rows.FindIndex(r => r.Valid(teamColumns[previousGroup]) && r[teamColumns[previousGroup]].Hyper == teamCell.Hyper);
					previousGroup--;
				}

				if (previousRank > -1)
				{
					var arrow = new Arrow();
					arrow.From.Add(new ZArrowEnd(previousRank, 5) { Expand = true });
					arrow.To.Add(new ZArrowEnd(rank, 5));
					arrow.Color = Utility.StringToColor(teamCell.Text);
					report.Columns[teamColumns[group] - 1].Arrows.Add(arrow);
				}
			}
		}

		/// <summary>Detailed report of a single game. One row for each player, plus total rows for each team and for the whole game.</summary>
		public static ZoomReport OneGame(League league, Game game)
		{
			ZoomReport report = new ZoomReport(game.LongTitle(),
											   "Rank,Name,Score,Tags +,Tags -,Tag Ratio,Score Ratio,TR\u00D7SR,Destroys,Denies,Got Denied,Yellow Card,Red Card,ID",
											   "center,left,integer,integer,integer,float,float,float,integer,integer,integer,integer,integer,integer,left",
											   ",,,Tags,Tags,Ratio,Ratio,Ratio,Base,Base,Base,Penalties,Penalties,")
			{
				MaxChartByColumn = true
			};
			report.Colors.BackgroundColor = default;
			report.Colors.OddColor = default;

			var sameWidths = new List<ZColumn>();
			report.SameWidths.Add(sameWidths);

			report.Columns[0].Rotate = true;
			for (int i = 3; i < report.Columns.Count; i++)
				report.Columns[i].Rotate = true;

			bool solo = 1.0 * game.Players().Count / game.Teams.Count < 1.5;  // True if most "teams" have one player.
			int colours = game.Teams.Select(gt => gt.Colour).Distinct().Count();
			var teams = game.Teams.Count >= colours * 2 ? game.Teams.OrderBy(gt => gt.Colour).ThenBy(gt => -gt.Points).ThenBy(gt => -gt.Score).ToList() : game.Teams;  // For a game like Lord of the Ring, group teams of the same colour together.

			var gameTotal = new GamePlayer();

			double maxScore = double.MinValue;
			int maxTags = 1;
			foreach (GameTeam gameTeam in teams)
			{
				var teamTotal = new GamePlayer();

				ZRow playerRow = null;
				foreach (GamePlayer gamePlayer in gameTeam.Players)
				{
					// Add a row for each player on the team.
					playerRow = new ZRow();

					Color color = (gamePlayer.Colour == Colour.None ? gameTeam.Colour : gamePlayer.Colour).ToColor();
					playerRow.Add(new ZCell(game.Rank(gamePlayer.PlayerId), ChartType.None, "N0", color));  // Rank

					if (league.LeaguePlayer(gamePlayer) == null)
						playerRow.Add(new ZCell("Player " + gamePlayer.PlayerId, color));
					else
					{
						var leaguePlayer = league.LeaguePlayer(gamePlayer);
						playerRow.AddCell(new ZCell(leaguePlayer.Name, color)).Hyper = PlayerHyper(league.LeagueTeam(gameTeam), leaguePlayer);
					}

					FillDetails(playerRow, gamePlayer, color, (double)game.TotalScore() / game.Players().Count);
					playerRow.Add(new ZCell(gamePlayer.PlayerId));
					maxScore = Math.Max(maxScore, gamePlayer.Score);
					maxTags = Math.Max(maxTags, Math.Max(gamePlayer.HitsOn, gamePlayer.HitsBy));

					teamTotal.Add(gamePlayer);
					gameTotal.Add(gamePlayer);

					report.Rows.Add(playerRow);
				}

				if (gameTeam.Adjustment != 0)
				{
					ZRow adjustmentRow = new ZRow();
					Color color = gameTeam.Colour.ToColor();

					adjustmentRow.Add(new ZCell());  // Rank.
					adjustmentRow.Add(new ZCell("Adjustment", color));

					var adjustment = new GamePlayer
					{
						Score = gameTeam.Adjustment
					};
					FillDetails(adjustmentRow, adjustment, color, 0);

					report.Rows.Add(adjustmentRow);
				}

				// Add a row for the team.
				if (!solo || gameTeam.Players.Count > 1 || gameTeam.Adjustment != 0 || (gameTeam.Players.Any() && gameTeam.Players[0].Score != gameTeam.Score))
				{
					ZRow teamRow = new ZRow();
					Color teamColor = gameTeam.Colour.ToColor();
					teamColor = Color.FromArgb(teamColor.A, (int)(teamColor.R * 0.75), (int)(teamColor.G * 0.75), (int)(teamColor.B * 0.75));

					teamRow.Add(new ZCell());  // Rank.

					if (league.LeagueTeam(gameTeam) == null)
						teamRow.Add(new ZCell("Team " + (gameTeam.TeamId ?? -1).ToString(CultureInfo.InvariantCulture), teamColor));
					else
					{
						ZCell teamCell = new ZCell(league.LeagueTeam(gameTeam).Name, teamColor)
						{
							Hyper = "team" + (gameTeam.TeamId ?? -1).ToString("D2", CultureInfo.InvariantCulture) + ".html"
						};
						teamRow.Add(teamCell);
					}

					teamTotal.Score = gameTeam.Score;
					FillDetails(teamRow, teamTotal, teamColor, (double)game.TotalScore() / game.Players().Count * gameTeam.Players.Count);

					report.Rows.Add(teamRow);
				}
				else
				{
					string teamName = league.LeagueTeam(gameTeam).Name;
					if (playerRow != null)
					{
						if (playerRow[1].Text != teamName)
							playerRow[1].Text = teamName + "(" + playerRow[1].Text + ")";
						playerRow[1].Hyper = "team" + (gameTeam.TeamId ?? -1).ToString("D2", CultureInfo.InvariantCulture) + ".html";
					}
				}
			}

			// Add an overall game average row.
			ZRow gameRow = new ZRow
			{
				new ZCell(),  // Rank
				new ZCell("Teams Average")  // Name
			};
			gameTotal.DivideBy(game.Teams.Count);
			FillDetails(gameRow, gameTotal, Color.Empty, game.TotalScore() / game.Teams.Count);

			report.Rows.Add(gameRow);

			report.RemoveZeroColumns();

			int maxHits = 1;
			var idCol = report.Columns.FindIndex(c => c.Text == "ID");

			if (game?.ServerGame?.Events?.Any() ?? false)
			{
				foreach (var gameTeam in teams)
				{
					var leagueTeam = league.LeagueTeam(gameTeam);

					foreach (var player1 in gameTeam.Players)
					{
						var leaguePlayer = league.LeaguePlayer(player1);
						string name = leaguePlayer == null ? player1.PlayerId : leaguePlayer.Name;
						Color color = (player1.Colour == Colour.None ? gameTeam.Colour : player1.Colour).ToColor();

						// Add a column for each player on the team.
						var column = new ZColumn(name)
						{
							Alignment = ZAlignment.Integer,
							Rotate = true,
							Color = color
						};
						if (!solo || gameTeam.Players.Count > 1)
							column.GroupHeading = leagueTeam == null ? "Team ??" : leagueTeam.Name;
						report.AddColumn(column);
						sameWidths.Add(column);
					}
				}

				// O-Zone does not tell us how many shots the player had on a base when we denied them. So make a list of the different numbers of points players
				// have scored for denying, and hopefully the smaller one represents one shot of deny, and larger ones represent multiple shots of deny.
				List<int> denyFoeScores = league.Games().SelectMany(g => g.ServerGame?.Events.Where(e => e.Event_Type == 61).Select(e => e.Score) ?? new List<int>()).Distinct().OrderBy(x => x).ToList();

				foreach (var row in report.Rows.Where(r => r.Valid(idCol)))
				{
					var player1 = game.Players().Find(p => p.PlayerId == row[idCol].Text);
					if (player1 == null)
						continue;

					// Add who-shot-who cells.
					var gameTeam = player1.GameTeam(league);
					foreach (var gameTeam2 in teams)
						foreach (var player2 in gameTeam2.Players)
						{
							ZCell cell;
							if (player1 == player2)
								cell = new ZCell("\u2572", row[0].Color);  // Diagonal Upper Left to Lower Right.
							else if (player1 is ServerPlayer p1 && player2 is ServerPlayer p2)
							{
								int count = game.ServerGame.Events.Count(x => x.ServerPlayerId == p1.ServerPlayerId && x.OtherPlayer == p2.ServerPlayerId && x.Event_Type < 14);
								cell = BlankZero(count, ChartType.Bar, gameTeam == gameTeam2 ? row[0].Color : Color.Empty);
								if (gameTeam != gameTeam2)
									cell.BarColor = ZReportColors.Darken(row[0].Color);
								maxHits = Math.Max(maxHits, count);
							}
							else
								cell = new ZCell();

							row.Add(cell);
						}

					// Add last column this-game-as-emojis text for this player.
					var points = new List<ChartPoint>();

					if (player1 is ServerPlayer player1sp)
					{
						int baseShots = 0;
						var eventsThisPlayer = game.ServerGame.Events.Where(x => x.ServerPlayerId == player1sp.ServerPlayerId && ((x.Event_Type >= 28 && x.Event_Type <= 34) || (x.Event_Type >= 37 && x.Event_Type <= 1404)));
						if (eventsThisPlayer.Any())
							points.Add(new ChartPoint(game.Time) { Marker = "\u200b" });  // Blank data point to calibrate to game start.
						foreach (var eevent in eventsThisPlayer)
						{
							var color = ((Colour)eevent.OtherTeam + 1).ToDarkColor();
							switch (eevent.Event_Type)
							{
								case 28: points.Add(new ChartPoint(eevent.Time) { Marker = "\U0001f7e8" }); break;  // warning: yellow square.
								case 29: points.Add(new ChartPoint(eevent.Time) { Marker = "\U0001f7e5" }); break;  // terminated: red square.
								case 30: points.Add(new ChartPoint(eevent.Time, baseShots % 2 == 0 ? 0.6 : 0.3, color) { Marker = "\u2022" }); baseShots++; break;  // hit base: small circle
								case 31: points.Add(new ChartPoint(eevent.Time, color: color) { Marker = "\u2b24" }); break;  // destroyed base: filled circle.
								case 32: points.Add(new ChartPoint(eevent.Time, color: color) { Marker = "\U0001f480" }); break;  // eliminated: skull
								case 33: points.Add(new ChartPoint(eevent.Time, color: color) { Marker = "!" }); break;  // hit by base
								case 34: points.Add(new ChartPoint(eevent.Time) { Marker = "!" }); break;  // hit by mine
								case 37: case 38: case 39: case 40: case 41: case 42: case 43: case 44: case 45: case 46:  // player tagged target
									points.Add(new ChartPoint(eevent.Time) { Marker = "!" }); break;
								case 60: points.Add(new ChartPoint(eevent.Time, color: color) { Marker = "\U0001fae2" }); break;  // O-Zone score denial points on ally: shocked face.
								case 61: case 1401: case 1402:  // score denial points: circle with slash, circle with cross
									int shotsDenied = eevent.Event_Type == 61 ? denyFoeScores.IndexOf(eevent.Score) + 1 : eevent.ShotsDenied;
									if (shotsDenied > 1)
										points.Add(new ChartPoint(eevent.Time, color: color) { Marker = new string('\u29bb', shotsDenied / 2) });  // If this is a game where you can deny for many shots (e.g. 10 shots to destroy a base or whatever) show a double-deny mark for each two shots denied.
									if (shotsDenied == 0 || shotsDenied % 2 == 1)
										points.Add(new ChartPoint(eevent.Time, color: color) { Marker = "\u2300" });  // Show remaining one deny hit if necessary.
									break;
								case 62: points.Add(new ChartPoint(eevent.Time) { Marker = "\U0001f620" }); break;  // O-Zone lose points for being denied by ally: angry face
								case 63: case 1403: case 1404:  // lose points for being denied: sad face, angry face
									points.Add(new ChartPoint(eevent.Time) { Marker = eevent.ShotsDenied < 2 ? "\U0001f61e" : "\U0001f620" }); break;
							}
						}
						if (eventsThisPlayer.Any())
							points.Add(new ChartPoint(game.ServerGame.EndTime) { Marker = "\u200b" });  // Blank data point to calibrate to game end.
					}

					row.Add(new ZCell() { ChartType = ChartType.XYScatter, Tag = points });
				}

				// Set title for this-game-as-emojis column.
				var caption = new List<string>();
				var eventsUsed = game.ServerGame.Events.Select(e => e.Event_Type).Distinct();
				if (eventsUsed.Contains(30)) caption.Add("Base hits");
				if (eventsUsed.Contains(31)) caption.Add("destroys");
				if (eventsUsed.Any(t => (60 <= t && t <= 63) || (1401 <= t && t <= 1404))) caption.Add("denies");
				if (eventsUsed.Contains(28) || eventsUsed.Contains(29)) caption.Add("penalties");
				if (eventsUsed.Contains(32)) caption.Add("eliminations");
				if (eventsUsed.Any(t => 33 <= t && t <= 46)) caption.Add("etc.");

				if (caption.Any())
				{
					caption[0] = caption[0][0].ToString().ToUpper() + caption[0].Substring(1);  // Capitalize first word in caption.

					report.AddColumn(new ZColumn(string.Join(", ", caption), ZAlignment.Left)
					{
						FillWidth = true
					}
					);
				}
			}

			report.RemoveColumn(idCol);

			report.CalculateFill = delegate (ZRow row, int col, double chartMin, double chartMax, ref double? fill)
			{
				if (row[0].Empty())
					return;
				if (report.Columns[col].Text == "Score")
					fill = row[col].Number / maxScore;
				if (report.Columns[col].GroupHeading == "Tags")
					fill = row[col].Number / maxTags;
				if (report.Columns[col].Color != Color.Empty)
					fill = row[col].Number / maxHits;
			};

			return report;
		}

		public static ZoomHtmlInclusion GameLegend(IEnumerable<Game> games)
		{
			var eventsUsed = games.Where(g => g.ServerGame != null).SelectMany(g => g.ServerGame.Events.Select(e => e.Event_Type)).Distinct();

			var sb = new StringBuilder("</div>\n<p>");
			bool bases = eventsUsed.Any(t => t == 30 || t == 31);

			if (bases) sb.Append("\u2022 and \u2b24 are hit and destroyed bases.<br/>\n");

			if (eventsUsed.Any(t => t == 1403 || t == 1404))
				sb.Append("\U0001f61e and \U0001f620 are one- and two-shot denied.<br/>\n");
			else if (eventsUsed.Any(t => t == 63))
				sb.Append("\U0001f61e is got denied. ");

			if (eventsUsed.Any(t => t == 61 || t == 1401 || t == 1402)) sb.Append("\u2300 and \u29bb are denied another player.<br/>\n");
			if (eventsUsed.Any(t => t == 60 || t == 62)) sb.Append("\U0001f620 is got denied by ally. \U0001fae2 is denied an ally.<br/>\n");

			if (eventsUsed.Contains(28)) sb.Append("\U0001f7e8 is warning (yellow card). ");
			if (eventsUsed.Contains(29)) sb.Append("\U0001f7e5 is termination (red card).");
			if (eventsUsed.Contains(28) || eventsUsed.Contains(29)) sb.Append("<br/>\n");

			if (eventsUsed.Contains(32)) sb.Append("\U0001f480 is player eliminated.<br/>\n");

			if (eventsUsed.Contains(33) && !eventsUsed.Any(t => t == 34 || (t >= 37 && t <= 46))) sb.Append("! is hit by base, or player self-denied.<br/>\n");
			if (eventsUsed.Any(t => t == 33 || t == 34 || t >= 37 && t <= 46)) sb.Append("! is hit by base or mine, or player self-denied, or player tagged target.<br/>\n");

			sb.Append("Tags+ includes shots on " + (bases ? "bases and " : "") + "teammates.<br/>\n");

			sb.Append(@"Your row shows how many times you hit each player. Your column shows how many times you got hit by each player.</p>
<p>""Worm"" charts show coloured lines for each team. Vertical dashed lines show time in minutes.<br/>
Sloped dashed lines show lines of constant score: 0 points, 10K points, etc. The slope of these lines shows the average rate of scoring of ""field points"" during the game.<br/>
Field points are points not derived from shooting bases, getting penalised by a referee, etc. A team whose score line is horizontal is scoring points  at the average field pointing rate for the game.<br/>
Base hits and destroys are shown with a mark in the colour of the base hit. Base destroys have the alias of the player destroying the base next to them.</p>
<div>");
			return new ZoomHtmlInclusion(sb.ToString());
		}

		/// <summary>Detailed report of a single player. One row for each game they played.</summary>
		public static ZoomReport OnePlayer(League league, LeaguePlayer player, List<LeagueTeam> teams)
		{
			ZoomReport report = new ZoomReport(string.IsNullOrEmpty(player.Name) ? "Player " + player.Id : player.Name,
											   "Time,Rank,Score,Tags +,Tags -,Tag Ratio,Score Ratio,TR\u00D7SR,Destroys,Denies,Got Denied,Yellow Card,Red Card",
											   "left,integer,integer,integer,integer,float,float,float,integer,integer,integer,integer,integer,integer",
											   ",,,Tags,Tags,Ratios,Ratios,Ratios,Base,Base,Base,Penalties,Penalties,")
			{
				MaxChartByColumn = true
			};
			report.Columns[1].Rotate = true;
			report.Colors.OddColor = default;

			report.Title += " \u2014 " + string.Join(", ", teams.Select(t => t.Name));
			if (teams.Count == 1)
				report.TitleHyper = TeamHyper(teams[0]);
			else
				report.Columns.Insert(1, new ZColumn("Team"));

			var played = league.Played(player);
			foreach (GamePlayer gamePlayer in played)
			{
				// Add a row for each game the player played.
				ZRow row = new ZRow();
				Color color = (gamePlayer.Colour == Colour.None ? gamePlayer.Colour : gamePlayer.Colour).ToColor();

				Game game = league.Game(gamePlayer);
				if (game == null)
					row.Add(new ZCell("Game ??", color));
				else
				{
					var gameCell = new ZCell(game.LongTitle(), color)
					{
						Hyper = GameHyper(game)
					};  // Game time
					row.Add(gameCell);
				}

				row.Add(new ZCell(gamePlayer.Rank, ChartType.Bar, "N0", color));

				if (teams.Count > 1)
					row.Add(TeamCell(league.LeagueTeam(gamePlayer)));

				FillDetails(row, gamePlayer, color, game == null ? double.NaN : game.TotalScore() / game.PlayerCount());

				report.Rows.Add(row);
			}

			report.Rows.Add(AveragesRow(report, "Average of " + played.Count().ToString() + " games"));

			report.RemoveZeroColumns();
			return report;
		}

		/// <summary> List a team and its players' performance in each game.  One player per column; one game per row.</summary>
		public static ZoomReport OneTeam(League league, bool includeSecret, LeagueTeam team, string path, DateTime from, DateTime to, bool description)
		{
			ZoomReport report = new ZoomReport(team.Name);

			var oddColor = report.Colors.OddColor;

			report.Colors.OddColor = default;

			report.AddColumn(new ZColumn("Game", ZAlignment.Left));

			var averages = new Dictionary<LeaguePlayer, double>();
			foreach (LeaguePlayer leaguePlayer in team.Players)
				if (leaguePlayer != null)
				{
					double score = 0;
					int count = 0;

					foreach (GameTeam gameTeam in league.Played(team, includeSecret))
						if (league.Game(gameTeam).Time > from && league.Game(gameTeam).Time < to)
						{
							GamePlayer gamePlayer = gameTeam.Players.Find(x => x.PlayerId == leaguePlayer.Id);
							if (gamePlayer != null)
							{
								score += gamePlayer.Score;
								count++;
							}
						}

					if (averages.Keys.Contains(leaguePlayer))
						throw (new Exception("Player " + leaguePlayer.Name + " already in averages."));
					averages.Add(leaguePlayer, count == 0 ? 0 : score / count);
				}

			List<KeyValuePair<LeaguePlayer, double>> averagesList = averages.ToList();
			averagesList.Sort(delegate (KeyValuePair<LeaguePlayer, double> x, KeyValuePair<LeaguePlayer, double> y)
			{
				return Math.Sign(y.Value - x.Value);
			}
							);
			List<LeaguePlayer> players = new List<LeaguePlayer>();
			foreach (var x in averagesList)
				players.Add(x.Key);

			team.Players.Clear();
			team.Players.AddRange(players);

			// Add a column for each player on this team.
			foreach (LeaguePlayer leaguePlayer in players)
			{
				report.AddColumn(new ZColumn(leaguePlayer.Name, ZAlignment.Integer, "Players")).Hyper = PlayerHyper(team, leaguePlayer);
			}
			report.AddColumn(new ZColumn("Total", ZAlignment.Integer, "Score"));

			if (league.IsPoints())
				report.AddColumn(new ZColumn("Points", ZAlignment.Float, "Score") { Rotate = true });
			else
				report.AddColumn(new ZColumn("Rank", ZAlignment.Integer) { Rotate = true });

			report.AddColumns("Score again,Tags +,Tags -,Tag Ratio,Score Ratio,TR\u00D7SR,Destroys,Conceded,Ratio,Denies,Got Denied,Yellow Card,Red Card,Played Against",
							  "integer,integer,integer,float,float,float,integer,integer,integer,integer,integer,integer,left",
							  ",Tags,Tags,Ratios,Ratios,Ratios,Base,Base,Base,Base,Base,Penalties,Penalties,");

			// TODO: add columns for total points for/against, total team tags for/against, total team denials for/against (from game.ServerGame.Events?)

			List<GameTeam> played = league.Played(team, includeSecret);
			DateTime previousGameDate = DateTime.MinValue;

			// Add a row for each of this team's games. Fill in values for team score and player scores.
			foreach (GameTeam gameTeam in played.OrderBy(gt => league.Game(gt).Time))
				if (from < league.Game(gameTeam).Time && league.Game(gameTeam).Time < to)
				{
					var game = league.Game(gameTeam);
					EnsureEvents(path, league, game);
					if (game.Time.Date > previousGameDate)  // We've crossed a date boundary, so
						report.AddRow(new ZRow()).Add(new ZCell(game.Time.ToShortDateString()));  // Create a row to show the new date.

					ZRow gameRow = new ZRow()
					{
						Color = report.Rows.Count % 2 == 0 ? default : oddColor
					};
					report.Rows.Add(gameRow);
					var timeCell = new ZCell(game.LongTitle())
					{
						Hyper = GameHyper(game)
					};
					gameRow.Add(timeCell);

					// Add player scores to player columns.
					foreach (LeaguePlayer leaguePlayer in players)
					{
						GamePlayer gamePlayer = gameTeam.Players.Find(x => league.LeaguePlayer(x) != null && league.LeaguePlayer(x).Id == leaguePlayer.Id);
						if (gamePlayer == null)
							gameRow.Add(new ZCell());
						else
							gameRow.Add(new ZCell(gamePlayer.Score, ChartType.Bar, "N0", gamePlayer.Colour.ToColor()));
					}

					gameRow.Add(new ZCell(gameTeam.Score, ChartType.Bar, "N0", gameTeam.Colour.ToColor()));  // team Total Score

					if (league.IsPoints())
					{
						if (game.IsPoints())
							gameRow.Add(new ZCell(gameTeam.Points, ChartType.None, "N0", gameTeam.Colour.ToColor()));  // Points
						else
							gameRow.Add(new ZCell());  // Points
					}
					else
						gameRow.Add(new ZCell(game.Teams.IndexOf(gameTeam) + 1));  // Rank

					var teamTotal = new GamePlayer();
					foreach (GamePlayer gamePlayer in gameTeam.Players)
						teamTotal.Add(gamePlayer);
					FillDetails(gameRow, teamTotal, Color.Empty, game.TotalScore() / game.Teams.Count);

					// Base Ratio: bases destroyed / bases conceded
					ZCell basesConceded;
					ZCell baseRatio;
					if (game.ServerGame?.Events == null)
					{
						basesConceded = new ZCell();
						baseRatio = new ZCell();
					}
					else
					{
						var basesTotal = game.Teams.Sum(t => t.Players.Sum(p => p.BaseDestroys));
						var thisDestroyed = game.ServerGame.Events.Count(e => e.Event_Type == 31 && e.OtherTeam == (int)gameTeam.Colour - 1);
						var basesThisTeam = gameTeam.Players.Sum(p => p.BaseDestroys);
						basesConceded = new ZCell(thisDestroyed, ChartType.Bar, "N0");
						if (basesThisTeam == 0 && thisDestroyed == 0)
							baseRatio = new ZCell((string)null);
						else if (thisDestroyed == 0)
							baseRatio = new ZCell(double.PositiveInfinity);
						else
							baseRatio = new ZCell(1.0 * basesThisTeam / thisDestroyed, ChartType.Bar, "P0");
					}
					gameRow.Insert(gameRow.Count - 4, basesConceded);
					gameRow.Insert(gameRow.Count - 4, baseRatio);

					if (game.Teams.Count < 10)  // Played Against
					{
						var text = new StringBuilder();
						var html = new StringBuilder();
						var svg = new StringBuilder();
						Colour currentColour = Colour.None;
						for (int i = 0; i < game.Teams.Count; i++)
						{
							var team2 = game.Teams[i];
							Colour team2Colour = team2.Colour;
							var team2Name = team2.TeamId == team.TeamId ? "\u25CF" : league.LeagueTeam(team2).Name;
							ColourSymbol(text, svg, ref currentColour, team2Colour, team2Name);

							string separator = i < game.Teams.Count - 1 ? ", " : "";
							ColourSymbol(text, svg, ref currentColour, Colour.None, separator);
						}

						gameRow.Add(new ZCell(text.ToString())
						{
							Html = html.ToString(),
							Svg = svg.ToString()
						});
					}

					previousGameDate = game.Time.Date;
				}  // if from..to; for Played

			var averageRow = AveragesRow(report, "Average of " + played.Count.ToString() + " games");

			DoRatio(report, averageRow, "Tags +", "Tags -", "Tag Ratio");
			double averageTotalScore = played.Any() ? played.Average(gt => league.Game(gt).TotalScore() / league.Game(gt).Teams.Count) : 0;
			if (averageTotalScore != 0)
				report.Cell(averageRow, "Score Ratio").Number = played.Average(gt => gt.Score) / averageTotalScore;
			report.Cell(averageRow, "TR\u00D7SR").Number = report.Cell(averageRow, "Tag Ratio").Number * report.Cell(averageRow, "Score Ratio").Number;
			DoRatio(report, averageRow, "Destroys", "Conceded", "Ratio");

			report.Rows.Add(averageRow);

			report.MaxChartByColumn = true;

			if (description)
				if (team.Players.Count == 1 && team.Name.Trim().ToLower() == team.Players[0].Name.Trim().ToLower())
					report.Description = "This report shows the team and player " + team.Name + ".  Each row is one game.";
				else
					report.Description = "This report shows the team " + team.Name + " and its players.  Each row is one game.";

			report.RemoveColumn(report.Columns.IndexOf(report.Columns.Find(c => c.Text == "Score again")));  // "Score again" is a column added to keep FillDetails() happy. It contains duplicate data.
			report.RemoveZeroColumns();
			return report;
		}

		/// <summary>Show overall stats for each pack, including a t test comparing it to all other packs combined.</summary>
		// Things I'm not doing right in PackReport:
		// I'm taking the ratio of two things (hits by / hit on). This is wrong -- hits by and hits on are each normally distributed, but a ratio is not. Instead I should log() it, because log(hits by / hit on) _is_ normally distributed (I think).
		// (I'm already doing something like this (but not exactly this) for Longitudinal.)
		// I'm scaling each pack score ratio and pack tag ratio by the player's tag ratio. Instead, I should do multivariate analysis where player identity is one of the variables.
		// I'm calculating _n_ different p values, and then dividing the p threshold by _n_ to avoid false positives. But this causes false negatives. See notes below for possible ways around this. 
		// False discovery rate. multivariate repeated measures. logit = p/(1-p). poisson model. 
		// Do some histograms of: #hits by each pack, #hits on each pack, #hitsby minus #hitson, ratios of each pack, logits of each pack, and see what's normally distributed.
		// Applied Linear Statistical Models, Kutner et al: ch 7, ch 11.5 bootstrapping, p 1034 questions of interest, ch27
		// Overlapping 95% confidence intervals. If top pack's confidence interval overlaps bottom pack's interval, there are no outliers.
		// Ellipse containing 95% of values on a scatter plot. (X and y axes are hits by and hits on.) Draw an ellipse for each pack; see if they overlap.
		public static ZoomReport PackReport(List<League> leagues, ReportTemplate rt)
		{
			bool longitudinal = rt.Settings.Contains("Longitudinal");

			// Build a list of player IDs.
			var solos = new List<string>();

			foreach (var league in leagues)
				foreach (var player in league.Players())
					if (player.Id != null && !solos.Contains(player.Id))
						solos.Add(player.Id);

			var round1Games = new Dictionary<League, IEnumerable<Game>>();
			foreach (var league in leagues)
			{
				var thisLeagueRound1Games = league.Games().Where(g => g.Title == "Round Robin" || g.Title == "Round 1");

				if (!thisLeagueRound1Games.Any())
					thisLeagueRound1Games = league.Games();

				round1Games.Add(league, thisLeagueRound1Games);
			}

			// Then build a solo ladder, showing tag ratios for each player ID, so we can normalise the data for the pack report.
			var soloLadder = new Dictionary<string, double>();
			foreach (var solo in solos)
			{
				int hitsBy = 0;
				int hitsOn = 0;
				double scoreSum = 0;
				double gameAverageSum = 0;

				foreach (var league in leagues)
				{
					var player = league.LeaguePlayer(solo);
					var played = player?.Played(round1Games[league]);

					if (player != null && played.Any())
					{
						hitsBy += played.Sum(x => x.HitsBy);
						hitsOn += played.Sum(x => x.HitsOn);
						scoreSum += played.Sum(x => x.Score);
						scoreSum += played.Average(x => x.Score);
						gameAverageSum += played.Average(x => league.Game(x) == null ? 0 : league.Game(x).TotalScore() / league.Game(x).Players().Count);
					}
				}

				if (hitsBy != 0 && hitsOn != 0)
					soloLadder.Add(solo, (double)hitsBy / hitsOn);
				else if (scoreSum != 0 && gameAverageSum != 0)
					soloLadder.Add(solo, scoreSum / gameAverageSum);  // When there's no hit data, fall back to score data.
			}

			// Assign each league a color, for longitudinal chart points.
			var leagueColors = new Dictionary<League, Color>();
			for (int i = 0; i < leagues.Count; i++)
				leagueColors.Add(leagues[i], boyntonColors[i % 9]);

			// Build list of games to report on.
			var games = new List<Game>();
			var gameColors = new Dictionary<Game, Color>();
			foreach (var league in leagues)
			{
				var games2 = league.Games().Where(g => g.Time > (rt.From ?? DateTime.MinValue) && g.Time < (rt.To ?? DateTime.MaxValue));
				games.AddRange(games2);
				foreach (var game in games2)
					gameColors.Add(game, leagueColors[league]);
			}

			games.Sort((x, y) => DateTime.Compare(x.Time, y.Time));

			// Now build the pack report.
			string title = rt.Title;
			var report = new ZoomReport((string.IsNullOrEmpty(title) ? (leagues.Count == 1 ? leagues[0].Title + " " : "") + "Pack Report" : title),
										"Rank,Pack,Score Ratio,t,p,Count,Tag Ratio,t,p,Count",
										"center,left,integer,float,float,integer,float,float,float,integer");

			if (longitudinal)
				report.Columns.Add(new ZColumn("Longitudinal", ZAlignment.Float));

			report.MaxChartByColumn = true;

			var packs = games.SelectMany(game => game.Players().Select(player => player.Pack)).Distinct().ToList();
			bool missingTags = false;  // True if any pack is missing some tag ratios.
			ChartType chartType = ChartTypeExtensions.ToChartType(rt.Setting("ChartType"));

			foreach (string pack in packs)
			{
				ZRow row = report.AddRow(new ZRow());

				row.Add(new ZCell(0, ChartType.None));  // 0: put in a temporary Rank
				row.Add(new ZCell(pack));  // 1: set up pack name

				// Sample 1 is "this pack".
				var scoreRatios = new List<double>();
				var tagRatios = new List<double>();
				var tagDifferences = new List<double>();
				var pointScoreRatios = new List<ChartPoint>();
				var pointTagRatios = new List<ChartPoint>();

				// Sample 2 is "all the other packs".
				int n2 = 0;
				int tagRatio2Count = 0;
				double scoreRatio2Sum = 0;
				double scoreRatio2SquaredSum = 0;
				double tagRatio2Sum = 0;
				double tagRatio2SquaredSum = 0;
				double tagDifference2Sum = 0;
				double tagDifference2SquaredSum = 0;
				int tagDifference2Count = 0;

				foreach (var game in games.Where(g => g.Players().Exists(p => p.Pack == pack)))
				{
					double gameTotalScore = 0;
					double gameTotalScale = 0;
					var players = game.Players();
					foreach (var player in players)
					{
						double scale = player.PlayerId != null && soloLadder.ContainsKey(player.PlayerId) ? soloLadder[player.PlayerId] : 1;
						gameTotalScore += 1.0 * player.Score / scale;
						if (player.HitsOn != 0)
							gameTotalScale += (double)player.HitsBy / player.HitsOn / scale;
					}

					foreach (var player in players)
					{
						double scale = player.PlayerId != null && soloLadder.ContainsKey(player.PlayerId) ? soloLadder[player.PlayerId] : 1;
						double scoreRatio = 1.0 * player.Score / (gameTotalScore - player.Score / scale) * (players.Count - 1) / scale;  // Scale this score ratio by this player's scale value, and by the average scaled scores of everyone else in the game.
						double logScoreRatio = ClampedLog(scoreRatio);  // I'm pretty sure that converting the ratio to a log makes it normally distributed again.
						double tagRatio = (double)player.HitsBy / player.HitsOn / scale;
						double logTagRatio = ClampedLog(tagRatio);

						if (player.Pack == pack)
						{
							scoreRatios.Add(logScoreRatio);
							pointScoreRatios.Add(new ChartPoint(game.Time, scoreRatio / (scoreRatio + 1), gameColors[game]));
							if (player.HitsBy != 0 || player.HitsOn != 0)
							{
								tagRatios.Add(logTagRatio);

								if (player.HitsOn == 0)
									pointTagRatios.Add(new ChartPoint(game.Time, 1.0, gameColors[game]));
								else
									pointTagRatios.Add(new ChartPoint(game.Time, tagRatio / (tagRatio + 1), gameColors[game]));

								tagDifferences.Add(player.HitsBy / scale - player.HitsOn);
							}
						}
						else
						{
							n2++;
							scoreRatio2Sum += logScoreRatio;
							scoreRatio2SquaredSum += logScoreRatio * logScoreRatio;
							if (player.HitsBy != 0 || player.HitsOn != 0)
							{
								tagRatio2Sum += logTagRatio;
								tagRatio2SquaredSum += logTagRatio * logTagRatio;
								tagRatio2Count++;
							}
							if (player.HitsBy != 0 || player.HitsOn != 0)
							{
								double tagDifference = player.HitsBy / scale - player.HitsOn;
								tagDifference2Sum += tagDifference;
								tagDifference2SquaredSum += Math.Pow(tagDifference, 2);
								tagDifference2Count++;
							}
						}
					}
				}

				row.AddCell(new ZCell(scoreRatios.Sum(x => Math.Exp(x)) / scoreRatios.Count, chartType, "P0")).Data.AddRange(scoreRatios);  // 2: Average score ratio. Convert log'ed back to un-log'ed for display value in cell.

				double t = tStatistic(scoreRatios.Count, scoreRatios.Sum(), scoreRatios.Sum(x => Math.Pow(x, 2)), n2, scoreRatio2Sum, scoreRatio2SquaredSum);
				double pValue = 1 - Erf(Math.Abs(t) / Math.Sqrt(2));

				if (scoreRatios.Count * 0.9 > tagRatios.Count) // Less than 90% of the results for this pack have tag ratios, so show score ratio statistics.
				{
					row.Add(new ZCell(t, ChartType.None, "F2"));  // 3: t statistic
					row.Add(new ZCell(pValue, ChartType.None, "G2"));  // 4: p value

					if (Math.Abs(pValue) < 0.05 / packs.Count)
						row.Last().Color = report.Colors.TitleBackColor;
					else if (Math.Abs(pValue) < 0.05)
						row.Last().Color = Color.FromArgb(0xFF, 0xF0, 0xF0);
				}
				else
				{
					row.Add(new ZCell("-"));  // t statistic
					row.Add(new ZCell("-"));  // p value
				}

				row.Add(new ZCell(scoreRatios.Count, ChartType.None, "F0"));  // 5: Total games played.

				if (tagRatios.Count == 0)
				{
					row.Add(new ZCell("-"));  // 6: Average tag ratio.
					row.Add(new ZCell("-"));  // 7: t statistic
					row.Add(new ZCell("-"));  // 8: p value
				}
				else
				{
					row.AddCell(new ZCell(tagRatios.Sum(x => Math.Exp(x)) / tagRatios.Count, chartType, "P0")).Data.AddRange(tagRatios);  // 6: Average tag ratio. Convert log'ed back to un-log'ed for display value in cell.

					t = tStatistic(tagRatios.Count, tagRatios.Sum(), tagRatios.Sum(x => Math.Pow(x, 2)), tagRatio2Count, tagRatio2Sum, tagRatio2SquaredSum);
					pValue = 1 - Erf(Math.Abs(t) / Math.Sqrt(2));

					row.Add(new ZCell(t, ChartType.None, "F2"));  // 7: t statistic
					row.Add(new ZCell(pValue, ChartType.None, "G2"));  // 8: p value

					if (Math.Abs(pValue) < 0.05 / packs.Count)
						row.Last().Color = Color.FromArgb(0xFF, 0xC0, 0xC0);
					else if (Math.Abs(pValue) < 0.05)
						row.Last().Color = Color.FromArgb(0xFF, 0xF0, 0xF0);
				}
				missingTags |= tagRatios.Count < scoreRatios.Count;

				row.Add(new ZCell(tagRatios.Count, ChartType.None, "F0"));  // 9: Total games used for tag ratio statistics.

				if (longitudinal)
				{
					if (tagRatios.Any())
						row.AddCell(new ZCell(null, ChartType.XYScatter, "P0")).Tag = pointTagRatios;  // 10: longitudinal scatter of tag ratios
					else
						row.AddCell(new ZCell(null, ChartType.XYScatter, "P0")).Tag = pointScoreRatios;  // 10: longitudinal scatter of score ratios
				}
			}  // foreach pack

			report.Rows = report.Rows.OrderByDescending(x => x[7].Number).ThenByDescending(x => x[3].Number).ToList();

			var tagRatiosCount = report.Rows.Sum(row => row[9].Number);

			// Assign ranks.
			for (int i = 0; i < report.Rows.Count; i++)
				report.Rows[i][0].Number = i + 1;

			// Do footer row.
			var averages = new ZRow
			{
				new ZCell("", Color.Gray),
				new ZCell("Averages", Color.Gray)
			};
			if (report.Rows.Any())
				for (int i = 2; i < report.Rows[0].Count; i++)
					if (report.Columns[i].Text == "Score Ratio" || report.Columns[i].Text == "Tag Ratio" || report.Columns[i].Text == "Count")
						averages.Add(new ZCell(report.Rows.Average(row => row[i].Number),
											   ChartType.None, report.Rows[0][i].NumberFormat, Color.Gray));
					else
						averages.Add(new ZCell("", Color.Gray));

			report.Rows.Add(averages);

			if (tagRatiosCount == 0)  // No tag ratios for any pack.
			{
				for (int i = 12; i >= 6; i--)
					report.RemoveColumn(i);
				foreach (var row in report.Rows)
					foreach (var cell in row)
						cell.ChartCell = report.Cell(row, "Score Ratio");
			}
			else if (report.Rows.Sum(row => row[5].Number) * 0.9 <= tagRatiosCount) // More than 90% of the results for this pack have tag ratios, so don't show score ratio statistics.
			{
				report.RemoveColumn(5);
				report.RemoveColumn(4);
				report.RemoveColumn(3);
				report.RemoveColumn(2);
				for (int i = 0; i < report.Rows.Count; i++)
				{
					report.Rows[i][0].ChartCell = report.Rows[i][2];
					report.Rows[i][1].ChartCell = report.Rows[i][2];
				}
			}

			if (rt.Settings.Contains("Description"))
			{
				report.Description = "This report shows the performance of each pack, each time it is used by a logged-on player. " +
					"Each score the pack gains is scaled by the player's ratio, effectively 'handicapping'. \n" +
					"You should ignore results from a pack where most of its games are played by a particular player. " +
					"You should ignore results from a pack with less than 20 or so games. \n" +
					"'t' is the result of Student's t test -- the further the number is from 0, the more this pack's average deviates from the average of all the rest of the packs. \n" +
					"'p' is the likelihood of the t test result occurring by chance." +
					"You should pay attention to any pack with a p value smaller than " + (0.05 / packs.Count).ToString("G2", CultureInfo.CurrentCulture) +
					" -- these results are statistically significant, meaning that there is less than a 5% chance that such results occurred by chance. \n" +
					"Once you know which packs are at the ends of the curve, you should remove any unusually good or bad packs. " +
					"In a team event, you can try to balance the colours, by removing the best pack from this colour, the worst from that colour, etc. \n";

				if (missingTags)
					report.Description += "If detailed tag data is not available, this report will only show score ratios. \n";

				if (longitudinal)
					report.Description += "The \"Longitudinal\" column shows the performance of each pack in each game over time -- higher means the pack did better. \n";
			}
			FinishReport(report, games, rt);

			return report;
		}

		/// <summary>Try to identify common errors in committed games.</summary>
		public static ZoomReport SanityReport(League league, List<Game> games, ReportTemplate rt, string path)
		{
			var report = new ZoomReport(ReportTitle("Sanity Check Report", league, rt),
										"League,Game,Team,Issue",
										"left,left,left,left");

			SanityReport(report, league, games, path);
			FinishSanityReport(report, rt);
			report.RemoveColumn(0);

			return report;
		}

		public static ZoomReport SanityReport(List<League> leagues, ReportTemplate rt, string path)
		{
			var report = new ZoomReport(string.IsNullOrEmpty(rt.Title) ? "Sanity Check Report for " + leagues.Count.ToString() + " leagues" : rt.Title,
										"League,Game,Team,Issue",
										"left,left,left,left");

			foreach (var league in leagues)
				SanityReport(report, league, league.Games().Where(g => g.Time > (rt.From ?? DateTime.MinValue) && g.Time < (rt.To ?? DateTime.MaxValue)).ToList(), path);

			FinishSanityReport(report, rt);

			return report;
		}

		static void SanityReport(ZoomReport report, League league, List<Game> games, string path)
		{
			if (!games.Any())
			{
				AddSanityCheckRow(report, "", "No games found in league " + league.Title + " for specified date/time range.");
				return;
			}

			var gameTeams = games.SelectMany(g => g.Teams);
			if (!gameTeams.Any())
			{
				AddSanityCheckRow(report, "", "No games with teams in them found in league " + league.Title);
				return;
			}

			int gamesWithPoints = games.Count(g => g.Teams.Any(t => t.Points != 0));
			double averageTeamPlayers = gameTeams.Average(t => t.Players.Count);
			double playersLoggedOn = gameTeams.Average(t => t.Players.Any() ? t.Players.Average(p => string.IsNullOrEmpty(p.PlayerId) ? 0 : 1) : 0);
			double coloursPerTeam = gameTeams.Average(gt => gt.Players.Select(gp => gp.Colour).Distinct().Count());

			foreach (var game in games)
			{
				var teams = game.Teams.Where(t => t.Players.Count < Math.Truncate(averageTeamPlayers));
				foreach (var team in teams)
					AddSanityCheckRow(report, league, game, team, string.Format("Team has only {0} players", team.Players.Count));

				teams = game.Teams.Where(t => t.Players.Count > Math.Round(averageTeamPlayers));
				foreach (var team in teams)
					AddSanityCheckRow(report, league, game, team, string.Format("Team has {0} players. (A player might have switched packs.)", team.Players.Count));

				if (playersLoggedOn > 0.75)
					foreach (var team in game.Teams)
						foreach (var player in team.Players.Where(p => string.IsNullOrEmpty(p.PlayerId)))
							AddSanityCheckRow(report, league, game, team, string.Format("Pack {0} did not log on. Score: {1}", player.Pack, player.Score));

				if (coloursPerTeam < 1.5)
					foreach (var team in game.Teams.Where(gt => gt.Players.Select(gp => gp.Colour).Distinct().Count() > 1))
						AddSanityCheckRow(report, league, game, team, string.Format("Team has multiple colour players: " + string.Join(", ", team.Players.Select(gp => gp.Colour).Distinct())));

				string gameTitle = game.Title?.ToLower();
				if (gamesWithPoints > games.Count() / 2 && (string.IsNullOrEmpty(game.Title) ||
					(!gameTitle.Contains("ascension") && !gameTitle.Contains("format") && !gameTitle.Contains("system d") && !gameTitle.Contains("final") && !gameTitle.Contains("track"))) &&
					!game.Teams.Any(t => t.Points != 0))
					AddSanityCheckRow(report, league, game, null, "Game does not have victory points set.");

				EnsureEvents(path, league, game);
			}

			if (games.Count(g => g.ServerGame?.EndTime != null) > league.GameCount() * 0.9)  // if most games have end times
			{
				// Look for games that have too short a duration. These may be games that have been ended early and replayed later and unintentionally committed.
				bool isGameDurationVariable = games.Select(g => g.Duration()).Distinct().Count() > games.Count() / 4.0;  // Probably true for elimination or other formats that can intentionally end early; probably false for formats not intended to end early.
				double averageDuration = games.Average(g => g.Duration().TotalSeconds);

				foreach (var game in games)
					if (!isGameDurationVariable && game.Duration().TotalSeconds < averageDuration - 1)
						AddSanityCheckRow(report, league, game, null, string.Format("Game is only {0} long, less than the average of {1}. This game might have been ended early and committed accidentally.", game.Duration().ToString("m\\:ss"), new TimeSpan(0, 0, (int)averageDuration).ToString("m\\:ss")));
			}
			else if (games.Count > 1)
			{
				// Look for games that are too short (by time between the start of this game and the start of the next). These may be games that have been ended early and replayed later and unintentionally committed.
				var durations = new List<TimeSpan>();
				for (int i = 0; i < games.Count() - 1; i++)
					durations.Add(games[i + 1].Time - games[i].Time);

				var durationsWithoutOutliers = durations.Where(d => d.TotalSeconds < 1800);  // Exclude last game of a day, etc. -- we only want games that have another game after them.
				double averageDuration = durationsWithoutOutliers.Average(d => d.TotalSeconds);
				double stdDevDuration = Math.Sqrt(durationsWithoutOutliers.Average(d => Math.Pow(d.TotalSeconds - averageDuration, 2)));

				for (int i = 0; i < games.Count() - 1; i++)
					if (durations[i].TotalSeconds < averageDuration - stdDevDuration)
						AddSanityCheckRow(report, league, games[i], null, string.Format("Time between this game and the next is only {0}, much less than the average of {1}. This game might have been ended early and committed accidentally.", durations[i].ToString("m\\:ss"), new TimeSpan(0, 0, (int)averageDuration).ToString("m\\:ss")));
			}

			var allGames = league.Games(true);
			foreach (var team in league.Teams())
				foreach (var player in team.Players)
					if (!allGames.Any(g => g.AllPlayers().Any(p => p.PlayerId == player.Id && p.TeamId == team.TeamId)))
						AddSanityCheckRow(report, team.Name, string.Format("Player {0} is listed on this team but plays no games for it.", player.Name));
		}

		static void FinishSanityReport(ZoomReport report, ReportTemplate rt)
		{
			if (report.Rows.Count == 0)
				AddSanityCheckRow(report, "", "No problems found. Hooray!");

			if (rt.Settings.Contains("Description"))
				report.Description = "This report lists possible problems with committed games.\nTake remedial action (e.g. by fixing the problem and recommitting the game) where appropriate.";
		}

		static bool LogFileNameBetween(string fileName, DateTime? from, DateTime? to)
		{
			try
			{
				string s = Path.GetFileNameWithoutExtension(fileName).Replace("game", "");
				var dt = DateTime.ParseExact(s, "yyyy-MM-ddTHH_mm_ss", CultureInfo.InvariantCulture);

				return (from == null || dt >= from) && (to == null || dt <= to);
			}
			catch
			{
				return false;
			}
		}

		static DateTime LogFileNameToDateTime(string fileName)
		{

			try
			{
				string s = Path.GetFileNameWithoutExtension(fileName).Replace("game", "");
				return DateTime.ParseExact(s, "yyyy-MM-ddTHH_mm_ss", CultureInfo.InvariantCulture);
			}
			catch
			{
				return default;
			}
		}

		public static ZoomReport PackHitsReport(ReportTemplate rt, string exportFolder)
		{
			ZoomReport report = new ZoomReport(ReportTitle("Pack Hits", null, rt),
												"Pack,Games,Chest,Back,Phasor,Left Shoulder,Right Shoulder,Chest,Back,Phasor,Left Shoulder,Right Shoulder,Total",
												"left,integer,integer,right,integer,right,integer,right,integer,right,integer,right,integer",
												",,Percentage,Percentage,Percentage,Percentage,Percentage,Hits Per Game,Hits Per Game,Hits Per Game,Hits Per Game,Hits Per Game,Hits Per Game");

			if (exportFolder == "" || exportFolder == null)
			{
				Console.WriteLine("Cannot find json exports");
				return report;
			}

			report.MaxChartByColumn = true;

			string jsonPath = Path.Combine(exportFolder, "json");

			var files = Directory.EnumerateFiles(jsonPath).Where(fileName => LogFileNameBetween(fileName, rt.From, rt.To));

			List<PackHits> packs = new List<PackHits>();

			foreach (var file in files)
			{
				string jsonLines = File.ReadAllText(file);
				JObject json = new JObject();
				JArray loggedEvents = new JArray();
				JArray players = new JArray();

				try
				{
					json = JsonConvert.DeserializeObject<JObject>(jsonLines);
					loggedEvents = json.Value<JArray>("Events");
					players = json.Value<JArray>("Players");
				}
				catch (Newtonsoft.Json.JsonException)
				{
					Console.WriteLine("JSON file at path ({0}) does not contain JSON data, event data ignored", file);
				}

				var packsInThisGame = new List<PackHits>();

				foreach (JObject evnt in loggedEvents.Cast<JObject>())
				{
					var eventNum = Int32.Parse(evnt["Event_Type"].ToString());
					var serverPlayerId = evnt["ServerPlayerId"].ToString();
					JObject player = players.Children<JObject>().FirstOrDefault(p => p["ServerPlayerId"] != null && p["ServerPlayerId"].ToString() == serverPlayerId);
					string packName = player?["Pack"].ToString();

					var pack = packs.Find(p => p.Name == packName);
					if (pack == null)
					{
						pack = new PackHits(packName);
						packs.Add(pack);
					}

					if (!packsInThisGame.Contains(pack))
						packsInThisGame.Add(pack);

					switch (eventNum)
					{
						case 14: case 21: pack.Phasor++; break;
						case 15: case 22: pack.Chest++; break;
						case 16: case 23: pack.FrontLeftShoulder++; break;
						case 17: case 24: pack.FrontRightShoulder++; break;
						case 20: case 27: pack.Back++; break;
					}
				}

				foreach (var pack in packsInThisGame)
					pack.Games++;
			}

			packs.Sort();

			foreach (PackHits pack in packs)
			{
				ZRow row = report.AddRow(new ZRow());

				int totalHits = pack.TotalHits();

				row.AddCell(new ZCell(pack.Name));
				row.AddCell(new ZCell(pack.Games, ChartType.Bar, "N0"));

				row.AddCell(new ZCell(1.0 * pack.Chest / totalHits, ChartType.Bar, "P1"));
				row.AddCell(new ZCell(1.0 * pack.Back / totalHits, ChartType.Bar, "P1"));
				row.AddCell(new ZCell(1.0 * pack.Phasor / totalHits, ChartType.Bar, "P1"));
				row.AddCell(new ZCell(1.0 * pack.FrontLeftShoulder / totalHits, ChartType.Bar, "P1"));
				row.AddCell(new ZCell(1.0 * pack.FrontRightShoulder / totalHits, ChartType.Bar, "P1"));

				row.AddCell(new ZCell(1.0 * pack.Chest / pack.Games, ChartType.Bar, "G3"));
				row.AddCell(new ZCell(1.0 * pack.Back / pack.Games, ChartType.Bar, "G2"));
				row.AddCell(new ZCell(1.0 * pack.Phasor / pack.Games, ChartType.Bar, "G2"));
				row.AddCell(new ZCell(1.0 * pack.FrontLeftShoulder / pack.Games, ChartType.Bar, "G2"));
				row.AddCell(new ZCell(1.0 * pack.FrontRightShoulder / pack.Games, ChartType.Bar, "G2"));
				row.AddCell(new ZCell(1.0 * totalHits / pack.Games, ChartType.Bar, "G3"));
			}

			report.Rows.Add(AveragesRow(report, "Averages"));

			var first = files.Min(fileName => LogFileNameToDateTime(fileName));
			var last = files.Max(fileName => LogFileNameToDateTime(fileName));
			report.Description = "Pack hits collated from " + files.Count() + " JSON files, from " + first + " to " + last + ".";

			return report;
		}

		/// <summary>List each player and their number of games, average score, tag ratio, etc.</summary>
		public static ZoomReport SoloLadder(League league, List<Game> games, ReportTemplate rt)
		{
			bool isDecimal = rt.FindSetting("isDecimal") >= 0;
			bool showZeroed = rt.FindSetting("showZeroed") >= 0;
			ChartType chartType = ChartTypeExtensions.ToChartType(rt.Setting("ChartType"));

			ZoomReport report = new ZoomReport(ReportTitle("Solo Ladder", league, rt),
											   "Rank,Player,Team,Average Score," + (showZeroed ? "Average Non-Zeroed Score," : "") + "TR\u00D7SR,Tag Ratio,Score Ratio,Tags +,Tags -,Av Rank,Destroys,Denies,Got Denied,Yellow Card,Red Card,Eliminated,Games,Dropped,Grade,Comments,Longitudinal",
											   "center,left,left,integer," + (showZeroed ? "integer," : "") + "float,float,float,float,float,float,integer,integer,integer,integer,integer,integer,integer,integer,integer,left,left",
											   ",,," + (showZeroed ? "," : "") + ",Ratios,Ratios,Ratios,Tags,Tags,,Base,Base,Base,Penalties,Penalties,,,,,,")
			{
				MaxChartByColumn = true,
				MultiColumnOK = true
			};

			report.Columns.First(c => c.Text == "Rank").Rotate = true;
			report.Columns.First(c => c.Text == "Eliminated").Rotate = true;
			report.Columns.First(c => c.Text == "Games").Rotate = true;
			report.Columns.First(c => c.Text == "Dropped").Rotate = true;

			double bestScore = double.MinValue;
			var bestScorers = new List<LeaguePlayer>();
			double bestScoreRatio = double.MinValue;
			var bestScoreRatioers = new List<LeaguePlayer>();
			double bestTagRatio = double.MinValue;
			var bestTagRatioers = new List<LeaguePlayer>();
			int atLeastN = rt.SettingInt("AtLeastN") ?? 1;
			bool showGrades = rt.FindSetting("ShowGrades") >= 0;
			bool showComments = rt.FindSetting("ShowComments") >= 0;

			if (showGrades)
				report.AddColumn(new ZColumn("Grade"));

			if (showComments)
				report.AddColumn(new ZColumn("Comment"));

			if (showZeroed)
				report.AddColumn(new ZColumn("ZeroedScore"));

			var playerTeams = league.BuildPlayerTeamList();
			foreach (var pt in playerTeams)
			{
				var player = pt.Key;
				var thisPlayersGames = games.Where(x => x.Players().Exists(y => y.PlayerId == player.Id));

				if (thisPlayersGames.Count() >= atLeastN && player.Name != null)
				{
					ZRow row = report.AddRow(new ZRow());
					row.Add(new ZCell(0, ChartType.None, "N0"));  // Temporary rank
					row.AddCell(new ZCell(player.Name)).Hyper = PlayerHyper(pt.Value[0], player);  // Player alias

					if (pt.Value.Count() == 1)
						row.Add(TeamCell(pt.Value.First()));
					else
						row.Add(new ZCell(string.Join(", ", pt.Value.Select(x => x.Name))));  // Team(s) played for

					var played = player.Played(thisPlayersGames);

					row.Add(DataCell(played.Select(x => (double)x.Score).ToList(), rt.Drops, chartType, isDecimal ? "N1" : "N0"));  // Av score
					if (showZeroed)
						row.Add(DataCell(played.Select(x => (double)x.GetZeroedScore()).ToList(), rt.Drops, chartType, isDecimal ? "N1" : "N0"));  // Av score

					List<double> scoreRatios = new List<double>();
					List<double> srxTrs = new List<double>();
					var pointRatios = new List<ChartPoint>();
					foreach (var play in played)
					{
						var game = league.Game(play);
						if (game != null)
						{
							var playerCount = game.Players().Count;
							var scoreRatio = (double)play.Score / game.TotalScore() * playerCount;
							var tagRatio = 1.0 * play.HitsBy / play.HitsOn;
							scoreRatios.Add(scoreRatio);
							srxTrs.Add(((double)play.Score) / game.TotalScore() * playerCount * tagRatio);
							pointRatios.Add(new ChartPoint(game.Time, scoreRatio / (scoreRatio + 1), Color.FromArgb(0xFF, 0x33, 0x00)));  // scarlet
							pointRatios.Add(new ChartPoint(game.Time, tagRatio / (tagRatio + 1), Color.FromArgb(0x3D, 0x42, 0x8B)));  // royal blue

							KeepBest(play.Score, ref bestScore, player, bestScorers);
							KeepBest(scoreRatio, ref bestScoreRatio, player, bestScoreRatioers);
							KeepBest(tagRatio, ref bestTagRatio, player, bestTagRatioers);
						}
					}

					row.Add(DataCell(srxTrs, rt.Drops, chartType, "P0"));  // SR x TR
					if (played.Max(x => x.HitsOn) == 0 && played.Max(x => x.HitsBy) == 0)
						row.Add(new ZCell(double.NaN));  // Tag ratio
					else
						row.Add(DataCell(played.Select(x => (double)x.HitsBy / x.HitsOn).ToList(), rt.Drops, chartType, "P0"));  // Tag ratio

					row.Add(DataCell(scoreRatios, rt.Drops, chartType, "P0"));  // Score ratio

					row.Add(DataCell(played.Select(x => (double)x.HitsBy).ToList(), rt.Drops, chartType, "N0"));  // Tags +
					row.Add(DataCell(played.Select(x => (double)x.HitsOn).ToList(), rt.Drops, chartType, "N0"));  // Tags -
					row.Add(DataCell(played.Select(x => (double)x.Rank).ToList(), rt.Drops, chartType, "N1"));  // Av rank
					row.Add(DataCell(played.Select(x => (double)x.BaseDestroys).ToList(), rt.Drops, ChartType.Bar, "N1"));
					row.Add(DataCell(played.Select(x => (double)x.BaseDenies).ToList(), rt.Drops, ChartType.Bar, "N1"));
					row.Add(DataCell(played.Select(x => (double)x.BaseDenied).ToList(), rt.Drops, ChartType.Bar, "N1"));
					row.Add(DataCell(played.Select(x => (double)x.YellowCards).ToList(), rt.Drops, ChartType.Bar, "G2"));
					row.Add(DataCell(played.Select(x => (double)x.RedCards).ToList(), rt.Drops, ChartType.Bar, "G2"));
					row.Add(new ZCell(played.Count(x => x.IsEliminated), ChartType.Bar, "N0"));

					row.Add(new ZCell(played.Count(), ChartType.None, "N0", default));  // Games

					if (rt.Drops == null)
						row.Add(new ZCell());  // games dropped
					else
					{
						int countAfterDrops = rt.Drops.CountAfterDrops(played.Count);
						if (countAfterDrops < played.Count)
							row.Add(new ZCell(played.Count - countAfterDrops, ChartType.None, "N0", default));  // games dropped
						else
							row.Add(new ZCell());  // games dropped
					}

					if (showGrades)
						row.AddCell(new ZCell(player.Grade));  // Player grade

					if (showComments)
						row.AddCell(new ZCell(player.Comment));  // Player comment

					if (rt.Settings.Contains("Longitudinal"))
						row.AddCell(new ZCell(null, ChartType.XYScatter, "P0")).Tag = pointRatios;  // Longitudinal scatter of score ratios and tag ratios.

					row[0].ChartCell = row[3];
					row[1].ChartCell = row[3];
					row[2].ChartCell = row[3];
					row[3].ChartCell = row[3];
				}
			}

			Console.WriteLine("SoloLadder column 9: " + report.Columns[9]);

			string orderBy = rt.Setting("OrderBy");
			int index = 0;
			if (orderBy == "tag ratio") index = report.Columns.FindIndex((c) => c.ToString() == "Tag Ratio");
			else if (orderBy == "score ratio") index = report.Columns.FindIndex((c) => c.ToString() == "Score Ratio");
			else if (orderBy == "TRxSR") index = report.Columns.FindIndex((c) => c.ToString() == "TR×SR");
			else index = report.Columns.FindIndex((c) => c.ToString() == "Average Score");

			report.Rows.Sort(delegate (ZRow x, ZRow y)
				{
					double? result = y[index].Number - x[index].Number;
					return Math.Sign((double)result);
				}
			);

			for (int i = 0; i < report.Rows.Count; i++)
				report.Rows[i][0].Number = i + 1;

			WriteBest(report, league, "score", bestScore, "N0", bestScorers);
			WriteBest(report, league, "score ratio", bestScoreRatio, "P0", bestScoreRatioers);
			WriteBest(report, league, "tag ratio", bestTagRatio, "P0", bestTagRatioers);

			int? topN = rt.SettingInt("ShowTopN");
			if (topN != null)
				for (int i = report.Rows.Count - 1; i >= topN; i--)
					report.Rows.RemoveAt(i);

			if (rt.Settings.Contains("Longitudinal"))
			{
				report.Rows[0].Last().Text = "1";
				report.RemoveZeroColumns();
				report.Rows[0].Last().Text = null;
				report.Description += " The Longitudinal column shows each game for each player. Red is score ratio; blue is tag ratio.";
				report.HtmlDescription += " The Longitudinal column shows each game for each player. Red is score ratio; blue is tag ratio.";
			}
			else
				report.RemoveZeroColumns();

			return report;
		}

		static void KeepBest(double thiss, ref double best, LeaguePlayer player, List<LeaguePlayer> bestList)
		{
			if (best < thiss)
			{
				best = thiss;
				bestList.Clear();
			}

			if (best == thiss)
				bestList.Add(player);
		}

		static void WriteBest(ZoomReport report, League league, string caption, double best, string format, List<LeaguePlayer> bests)
		{
			if (bests.Count == 0)
				return;

			report.Description += string.Format("Best {0} was {1:" + format + "} by {2}. ", caption, best, string.Join(", ", bests.Select(p => p.Name)));
			report.HtmlDescription += string.Format("Best {0} was {1:" + format + "} by {2}. ", caption, best, string.Join(", ", bests.Select(p => "<a href=\"team" + league.LeagueTeam(p).TeamId + ".html#player" + p.Id + "\">" + p.Name + "</a>")));
		}

		public static ZoomReport TermReport(League league, List<Game> games, ReportTemplate rt)
		{
			ChartType chartType = ChartTypeExtensions.ToChartType(rt.Setting("ChartType"));

			ZoomReport report = new ZoomReport(ReportTitle("Term Report", league, rt),
												"Rank,Player,Team,Total,Red,Yellow,Verbals,Other,Games",
												"center,left,left,integer,integer,integer,integer,integer,integer",
												",,,Penalties,Penalties,Penalties,Penalties,Penalties,")
			{
				MaxChartByColumn = true,
				MultiColumnOK = true
			};
			int atLeastN = rt.SettingInt("AtLeastN") ?? 1;

			var playerTeams = league.BuildPlayerTeamList();
			foreach (var pt in playerTeams)
			{
				var player = pt.Key;
				var thisPlayersGames = games.Where(x => x.Players().Exists(y => y.PlayerId == player.Id));

				if (thisPlayersGames.Count() >= atLeastN && player.Name != null)
				{
					ZRow row = report.AddRow(new ZRow());
					row.Add(new ZCell(0, ChartType.None, "N0"));  // Temporary rank
					row.AddCell(new ZCell(player.Name)).Hyper = PlayerHyper(pt.Value[0], player);  // Player alias

					if (pt.Value.Count() == 1)
						row.Add(TeamCell(pt.Value.First()));
					else
						row.Add(new ZCell(string.Join(", ", pt.Value.Select(x => x.Name))));  // Team(s) played for

					var played = player.Played(thisPlayersGames);

					row.Add(TotalDataCell(played.Select(x => (double)(x.TermRecords?.Count() ?? 0)).ToList(), rt.Drops, ChartType.Bar, "N0"));
					row.Add(TotalDataCell(played.Select(x => (double)(x.TermRecords?.FindAll(r => r.Type == TermType.Red)?.Count() ?? 0)).ToList(), rt.Drops, ChartType.Bar, "N0"));
					row.Add(TotalDataCell(played.Select(x => (double)(x.TermRecords?.FindAll(r => r.Type == TermType.Yellow)?.Count() ?? 0)).ToList(), rt.Drops, ChartType.Bar, "N0"));
					row.Add(TotalDataCell(played.Select(x => (double)(x.TermRecords?.FindAll(r => r.Type == TermType.Verbal)?.Count() ?? 0)).ToList(), rt.Drops, ChartType.Bar, "N0"));
					row.Add(TotalDataCell(played.Select(x => (double)(x.TermRecords?.FindAll(r => r.Type == TermType.Other)?.Count() ?? 0)).ToList(), rt.Drops, ChartType.Bar, "N0"));

					row.Add(new ZCell(played.Count(), ChartType.None, "N0", default));  // Games

				}
			}

			report.Rows.Sort(delegate (ZRow x, ZRow y)
			{
				int index = 0;
				index = report.Columns.FindIndex((c) => c.ToString() == "Total");

				double? result = y[index].Number - x[index].Number;
				if (result == 0)
				{
					index = report.Columns.FindIndex((c) => c.ToString() == "Red");
					result = y[index].Number - x[index].Number;
				}
				if (result == 0)
				{
					index = report.Columns.FindIndex((c) => c.ToString() == "Yellow");
					result = y[index].Number - x[index].Number;
				}

				return Math.Sign((double)result);
			});

			report.Rows.RemoveAll(r =>
			{
				int index = 0;
				index = report.Columns.FindIndex((c) => c.ToString() == "Total");
				double value = (double)r[index].Number;
				return value == 0;
			});

			for (int i = 0; i < report.Rows.Count; i++)
				report.Rows[i][0].Number = i + 1;

			int? topN = rt.SettingInt("ShowTopN");

			if (topN != null)
				for (int i = report.Rows.Count - 1; i >= topN; i--)
					report.Rows.RemoveAt(i);

			report.RemoveZeroColumns();

			return report;
		}

		/// <summary>List each team and their number of games, average score, victory points, etc.</summary>
		public static ZoomReport TeamLadder(League league, List<Game> games, ReportTemplate rt)
		{
			bool isDecimal = rt.FindSetting("isDecimal") >= 0;
			bool showZeroed = rt.FindSetting("showZeroed") >= 0;
			ChartType chartType = ChartTypeExtensions.ToChartType(rt.Setting("ChartType"));
			bool ratio = false;
			bool scaled = rt.FindSetting("OrderBy") > 0 && rt.Setting("OrderBy").StartsWith("scaled");
			bool showColours = rt.Settings.Contains("ShowColours");

			ZoomReport report = new ZoomReport(ReportTitle("Team Ladder", league, rt), "Rank,Team", "center,left")
			{
				MaxChartByColumn = true,
				MultiColumnOK = true
			};

			var ladder = Ladder(league, games, rt);

			int atLeastN = rt.SettingInt("AtLeastN") ?? 1;

			var coloursUsed = games.SelectMany(g => g.Teams.Select(t => t.Colour)).Distinct().OrderBy(c => c);
			var colourTotals = new Dictionary<Colour, List<int>>();

			if (showColours)
			{
				var colourColumns = new List<ZColumn>();
				foreach (Colour c in coloursUsed)
				{
					colourColumns.Add(report.AddColumn(new ZColumn("1st", ZAlignment.Integer, c.ToString())));
					colourColumns.Add(report.AddColumn(new ZColumn("2nd", ZAlignment.Integer, c.ToString())));
					colourColumns.Add(report.AddColumn(new ZColumn("3rd", ZAlignment.Integer, c.ToString())));

					colourTotals.Add(c, new List<int>());
				}
				report.SameWidths.Add(colourColumns);
			}

			if (league.IsPoints())
				report.AddColumn(new ZColumn("Points", ZAlignment.Float));

			double scoreMin = games.Any() ? games.Min(g => g.Teams.Min(t => t.Score)) : 0;
			double scoreRange = games.Any() ? games.Max(g => g.Teams.Max(t => t.Score)) - scoreMin : 0;
			double victoryPointsMin = games.Any() ? games.Min(g => g.Teams.Min(t => t.Points)) : 0;
			double victoryPointsRange = games.Any() ? games.Max(g => g.Teams.Max(t => t.Points)) - victoryPointsMin : 0;

			report.AddColumn(new ZColumn(ratio ? "Score Ratio" : "Average Score", ZAlignment.Float));
			if (showZeroed)
				report.AddColumn(new ZColumn("Average Non-Zeroed Score", ZAlignment.Float));
			report.AddColumn(new ZColumn("Games", ZAlignment.Integer));

			if (rt.Drops != null && rt.Drops.HasDrops())
				report.AddColumn(new ZColumn("Dropped", ZAlignment.Integer) { Rotate = true });

			if (rt.Settings.Contains("Longitudinal"))
				report.AddColumn(new ZColumn("Longitudinal"));  // Longitudinal scatter of score ratios and tag ratios.

			ZCell barCell = null;

			List<int> countList = new List<int>();  // Number of games each team has played, for scaling.
			int maxPlace = 1;

			foreach (TeamLadderEntry entry in ladder)  // Create a row for each League team.
			{
				var team = entry.Team;

				ZRow row = new ZRow
				{
					new ZCell(0),  // put in a temporary Rank

					TeamCell(team)
				};

				var colourCounts = new Dictionary<Colour, List<int>>();

				if (showColours)
				{
					foreach (Colour c in coloursUsed)
						colourCounts.Add(c, new List<int>());

					foreach (GameTeam gameTeam in league.Played(games, team))  // Roll through this team's games.
					{
						int rank = league.Game(gameTeam).Teams.IndexOf(gameTeam);

						// Add the team's rank in this game to the colourCounts,
						while (colourCounts[gameTeam.Colour].Count <= rank)
							colourCounts[gameTeam.Colour].Add(0);
						colourCounts[gameTeam.Colour][rank]++;

						// and to colourTotals.
						while (colourTotals[gameTeam.Colour].Count <= rank)
							colourTotals[gameTeam.Colour].Add(0);
						colourTotals[gameTeam.Colour][rank]++;
					}

					foreach (Colour c in coloursUsed)
						for (int rank = 0; rank < 3; rank++)
							if (colourCounts[c].Count > rank && colourCounts[c][rank] > 0)
							{
								row.Add(new ZCell(colourCounts[c][rank], ChartType.Bar, "N0", c.ToColor()));
								maxPlace = Math.Max(maxPlace, colourCounts[c][rank]);
							}
							else
								row.Add(new ZCell("0", c.ToColor()));
				}

				if (league.IsPoints())
				{
					barCell = new ZCell(entry.Points);  // league points scored
					row.Add(barCell);  // league points scored
				}

				ZCell scoreCell;
				if (entry.ScoreList.Count == 0)
					scoreCell = new ZCell("-");     // average game scores
				else
				{
					//scoreCell = DataCell(scoreList, rt.Drops, chartType, "N0");
					scoreCell = new ZCell(0, chartType)
					{
						Number = entry.ScoreList.Average(),
						NumberFormat = ratio ? "P1" : isDecimal ? "N1" : "N0"
					};

					if (ratio)
						scoreCell.Data.AddRange(entry.ScoreList.Select(x => x / entry.ScoreList.Average()));  // average game score ratio
					else
						scoreCell.Data.AddRange(entry.ScoreList);  // average game score
				}
				row.Add(scoreCell);     // average game scores

				if (showZeroed)
				{
					ZCell zeroScoreCell;
					if (entry.ZeroedScoreList.Count == 0)
						zeroScoreCell = new ZCell("-");     // average game scores
					else
					{
						//scoreCell = DataCell(scoreList, rt.Drops, chartType, "N0");
						zeroScoreCell = new ZCell(0, chartType)
						{
							Number = entry.ZeroedScoreList.Average(),
							NumberFormat = ratio ? "P1" : isDecimal ? "N1" : "N0"
						};
						zeroScoreCell.Data.AddRange(entry.ScoreList);  // average game score
					}
					row.Add(zeroScoreCell);     // average game scores
				}

				if (!league.IsPoints())
					barCell = scoreCell;

				countList.Add(entry.ScoreList.Count + entry.Dropped);

				row.Add(new ZCell(entry.ScoreList.Count + entry.Dropped, ChartType.None, "N0"));  // games played

				if (entry.Dropped > 0)
					row.Add(new ZCell(entry.Dropped, ChartType.None, "N0"));  // games dropped

				if (showColours)
				{
					for (int i = 2; i < coloursUsed.Count() * 3 + 1; i++)
						row[i].ChartCell = row[i];
					for (int i = coloursUsed.Count() * 3 + 2; i < row.Count; i++)
						row[i].ChartCell = barCell;
				}
				else
					foreach (ZCell cell in row)
						cell.ChartCell = barCell;

				if (rt.Settings.Contains("Longitudinal"))
				{
					var pointRatios = new List<ChartPoint>();
					foreach (GameTeam gameTeam in league.Played(games, team))  // Roll through this team's games.
					{
						var game = league.Game(gameTeam);

						var scoreRatio = gameTeam.Score / game.Teams.Average(t => t.Score);
						pointRatios.Add(new ChartPoint(game.Time, (gameTeam.Score - scoreMin) / scoreRange * 0.9 + 0.05, Color.FromArgb(0xFF, 0x33, 0x00)));  // scarlet

						if (league.IsPoints())
						{
							if (game.Teams.Any(t => t.Points != 0) && victoryPointsRange > 0)
								pointRatios.Add(new ChartPoint(game.Time, (gameTeam.Points - victoryPointsMin) / victoryPointsRange * 0.9 + 0.05, Color.FromArgb(0x3D, 0x42, 0x8B)));  // royal blue
							else
								pointRatios.Add(new ChartPoint(game.Time, 1 - (game.Teams.IndexOf(gameTeam) / (game.Teams.Count - 1) * 0.9 + 0.05), Color.FromArgb(0x3D, 0x42, 0x8B)));  // rank, royal blue
						}
					}
					row.AddCell(new ZCell(null, ChartType.XYScatter, "P0")).Tag = pointRatios;  // Longitudinal scatter of score ratios and tag ratios.
				}

				if (entry.ScoreList.Count + entry.Dropped >= atLeastN)
					report.Rows.Add(row);
			}  // foreach team in league.Teams

			bool more = false;  // Are there teams with more than the mode number of games?
			bool less = false;  // Are there teams with less than the mode number of games?
			int mode = 0;

			if (rt.Settings.Contains("ScaleGames") && countList.Any() && countList.Min() != countList.Max())  // Find the mode, and add scaled columns.
			{
				// Calculate mode, the number of games _most_ teams have played.
				var groups = countList.GroupBy(x => x);
				int maxCount = groups.Max(g => g.Count());
				mode = groups.Last(g => g.Count() == maxCount).Key;

				if (league.IsPoints())
					report.AddColumn(new ZColumn("Scaled points", ZAlignment.Right));

				int gamesColumn = report.Columns.FindIndex(x => x.Text == "Games");

				foreach (ZRow row in report.Rows)
				{
					int count = gamesColumn == -1 ? 1 : (int)row[gamesColumn].Number;

					if (league.IsPoints())
					{
						if (mode != count && count > 0)
						{
							row.Add(new ZCell((report.Cell(row, "Points").Number * mode / count), ChartType.None, "F1"));  // scaled points
							if (mode < count)
								more = true;
							else
								less = true;
						}
						else
							row.Add(new ZCell());  // scaled points
					}
				}
			}  // if ScaleGames

			for (int i = 0; i < report.Rows.Count; i++)
				report.Rows[i][0].Number = i + 1;

			int maxTotal = 1;
			if (showColours)  // Add a Totals row at the bottom of the report.
			{
				ZRow row = report.AddRow(new ZRow());
				row.Add(new ZCell("", Color.Gray));  // Blank rank.
				row.Add(new ZCell("Totals", Color.Gray));  // "Team" name.

				foreach (Colour c in coloursUsed)
					for (int rank = 0; rank < 3; rank++)
					{
						Color dark = Color.FromArgb((c.ToColor().R + Color.Gray.R) / 2, (c.ToColor().G + Color.Gray.G) / 2, (c.ToColor().B + Color.Gray.B) / 2);
						if (colourTotals[c].Count > rank)
						{
							row.Add(new ZCell(colourTotals[c][rank], ChartType.Bar, null, dark));
							maxTotal = Math.Max(maxTotal, colourTotals[c][rank]);
						}
						else
							row.Add(new ZCell("0", dark));
					}

				if (league.IsPoints())
					row.Add(new ZCell(ladder.Sum(e => e.Points) / ladder.Count(), ChartType.None, "f1", Color.Gray));  // average league points scored

				if (ratio)
					row.Add(new ZCell(ladder.Sum(e => e.Score) * 100.0 / ladder.Count(), ChartType.None, "P1", Color.Gray));  // average game score ratio
				else
					row.Add(new ZCell(ladder.Sum(e => e.Score) / ladder.Count(), ChartType.None, isDecimal ? "N1" : "N0", Color.Gray));  // average game score

				row.Add(new ZCell(countList.Average(), ChartType.None, "f1", Color.Gray));  // average games played

				if (rt.Drops != null && rt.Drops.HasDrops())
					row.Add(new ZCell());  // games dropped
			}

			int? topN = rt.SettingInt("ShowTopN");
			if (topN != null)
				for (int i = report.Rows.Count - 1; i >= topN; i--)
					report.Rows.RemoveAt(i);

			for (int i = 0; i < report.Rows.Count; i++)
				report.Rows[i][0].Number = i + 1;

			if (rt.Settings.Contains("Description"))
			{
				report.Description = "This report ranks teams.";

				FinishReport(report, games, rt);

				report.CalculateFill = delegate (ZRow row, int col, double chartMin, double chartMax, ref double? fill)
				{
					if (string.IsNullOrEmpty(report.Columns[col].GroupHeading))
						return;
					if (row == report.Rows.Last())
						fill = row[col].Number / maxTotal;
					else
						fill = row[col].Number / maxPlace;
				};

				if (more && less)
					report.Description += " Teams with more or less than " + mode.ToString(CultureInfo.CurrentCulture) + " games have been scaled down or up. This is shown in the Scaled column.";
				else if (more)
					report.Description += " Teams with more than " + mode.ToString(CultureInfo.CurrentCulture) + " games have been scaled down. This is shown in the Scaled column.";
				else if (less)
					report.Description += " Teams with less than " + mode.ToString(CultureInfo.CurrentCulture) + " games have been scaled up. This is shown in the Scaled column.";

				if (showColours)
					report.Description += " For each team, the report shows the number of times they placed first, second and third on each colour. The Totals row shows the total number of firsts, seconds and thirds that were scored by each colour.";

				if (rt.Settings.Contains("Longitudinal"))
					report.Description += " The Longitudinal column shows each game for each team. Red is score ratio; blue is victory points or rank.";

				if (report.Description == "This report ranks teams. ")  // No interesting boxes are checked,
					report.Description = "";  // so this description is too boring to show.
			}
			else
				FinishReport(report, games, rt);

			return report;
		}

		/// <summary>Build a square table showing how many times each team has played (and beaten) each other team.</summary>
		public static ZoomReport TeamsVsTeams(League league, List<Game> games, ReportTemplate rt)
		{
			ZoomReport report = new ZoomReport(ReportTitle("Teams vs Teams", league, rt), "Team", "left");

			List<LeagueTeam> teams = league.GetTeamLadder();

			foreach (var team1 in teams)
			{
				var column = new ZColumn(team1.Name, ZAlignment.Center)
				{
					Hyper = TeamHyper(team1),
					Rotate = true
				};
				report.AddColumn(column);

				ZRow row = report.AddRow(new ZRow());

				row.Add(TeamCell(team1));

				foreach (var team2 in teams)
				{
					var cellGames = games.FindAll(x => x.Teams.Any(y => league.LeagueTeam(y) == team1) &&
													   x.Teams.Any(z => league.LeagueTeam(z) == team2));  // Get games that include these two teams.
					ZCell cell;
					if (team1 == team2)
					{
						cell = new ZCell("\u2572", report.Colors.TitleBackColor)
						{
							Number = 1,  // Ensure that ZoomReport.Widths will set sensible widths for all columns.
							NumberFormat = "F1"  // Ensure that ZoomReport.Widths will set sensible widths for all columns.
						};
					}
					else if (cellGames.Count == 0)
						cell = new ZCell((string)null);
					else
					{
						var wins = cellGames.Count(x => x.Teams.FindIndex(y => league.LeagueTeam(y) == team1) < x.Teams.FindIndex(z => league.LeagueTeam(z) == team2));
						cell = new ZCell(wins.ToString(CultureInfo.CurrentCulture) +
											 "/" + cellGames.Count().ToString(CultureInfo.CurrentCulture))
						{
							Number = (double)wins / cellGames.Count(),
							ChartType = ChartType.Bar
						};

						if (cellGames.Count == 1)
							cell.Hyper = GameHyper(cellGames[0], rt);
					}
					row.Add(cell);
				}
			}

			if (rt.Settings.Contains("Description"))
				report.Description = "This report shows how may times each team has played and beaten each other team.";

			FinishReport(report, games, rt);
			return report;
		}

		/// <summary>Show overall hits on each pack. Use to identify possible pack faults.</summary>
		public static ZoomReport TechReport(List<League> leagues, string title, DateTime? from, DateTime? to, ChartType chartType, bool description)
		{
			var games = new List<Game>();

			foreach (var league in leagues)
				games.AddRange(league.Games().Where(g => g.Time > (from ?? DateTime.MinValue) && g.Time < (to ?? DateTime.MaxValue) && g.ServerGame != null));

			var packsUsed = games.Select(g => g.ServerGame).SelectMany(sg => sg.Events.Select(e => e.ServerPlayerId)).Distinct().OrderBy(id => String.Format("{0,3}", id));

			var report = new ZoomReport((string.IsNullOrEmpty(title) ? (leagues.Count == 1 ? leagues[0].Title + " " : "") + "Tech Report" : title) + FromTo(games, from, to),
										"Pack,Name, Games,Front,Back,Left,Right,Laser,Total",
										"center,left,integer,integer,integer,integer,integer,integer,integer,integer",
										",,,Hits On Per Game,Hits On Per Game,Hits On Per Game,Hits On Per Game,Hits On Per Game,Hits On Per Game")
			{
				MaxChartByColumn = true
			};

			report.Colors.OddColor = default;

			// EventType (see P&C ng_event_types):
			//  14..20: tagged by foe (in various hit locations: laser, front, left shoulder, right shoulder, left back shoulder (never used), right back shoulder (never used), back);
			//  21..27: tagged by ally.

			foreach (var pack in packsUsed)
			{
				var gamesThisPack = games.Where(g => g.Players().Any(p => p is ServerPlayer sp && sp.ServerPlayerId == pack) && g.ServerGame.Events.Any(e => e.ServerPlayerId == pack));
				int gameCount = gamesThisPack.Count();

				var row = new ZRow
				{
					new ZCell(pack),
					new ZCell(gamesThisPack.First().Players().Find(p => p is ServerPlayer sp && sp.ServerPlayerId == pack).Pack),
					new ZCell(gameCount, ChartType.None),
					DataCell(gamesThisPack.Select(g => (double)g.ServerGame.Events.Count(e => e.ServerPlayerId == pack && e.Event_Type == 15 || e.Event_Type == 22)).ToList(), null, chartType, "N1"),
					DataCell(gamesThisPack.Select(g => (double)g.ServerGame.Events.Count(e => e.ServerPlayerId == pack && e.Event_Type == 20 || e.Event_Type == 27)).ToList(), null, chartType, "N1"),
					DataCell(gamesThisPack.Select(g => (double)g.ServerGame.Events.Count(e => e.ServerPlayerId == pack && e.Event_Type == 16 || e.Event_Type == 23)).ToList(), null, chartType, "N1"),
					DataCell(gamesThisPack.Select(g => (double)g.ServerGame.Events.Count(e => e.ServerPlayerId == pack && e.Event_Type == 17 || e.Event_Type == 24)).ToList(), null, chartType, "N1"),
					DataCell(gamesThisPack.Select(g => (double)g.ServerGame.Events.Count(e => e.ServerPlayerId == pack && e.Event_Type == 14 || e.Event_Type == 21)).ToList(), null, chartType, "N1"),
					DataCell(gamesThisPack.Select(g => (double)g.ServerGame.Events.Count(e => e.ServerPlayerId == pack && e.Event_Type >= 14 && e.Event_Type <= 27)).ToList(), null, chartType, "N1")
				};

				report.Rows.Add(row);
			}

			// Do it all again for a summary row.
			int gameTotal = games.Select(g => g.ServerGame).Count(g => g.Events.Any());
			if (gameTotal > 0)
			{
				var row = new ZRow
				{
					new ZCell(),
					new ZCell("Total"),
					new ZCell(gameTotal, ChartType.None),
					new ZCell(0, ChartType.Histogram, "N1"),
					new ZCell(0, ChartType.Histogram, "N1"),
					new ZCell(0, ChartType.Histogram, "N1"),
					new ZCell(0, ChartType.Histogram, "N1"),
					new ZCell(0, ChartType.Histogram, "N1"),
					new ZCell(0, ChartType.Histogram, "N1")
				};

				for (int i = 3; i < report.Columns.Count; i++)
				{
					foreach (var packRow in report.Rows)
						row[i].Data.Add((double)packRow[i].Number);
					row[i].Number = row[i].Data.Average();
				}

				report.Rows.Add(row);

				row.Color = report.Colors.TitleBackColor;
			}

			if (description)
				report.Description = @"This report shows the proportion of hits on each pack in each location. If a pack is hit less in a location, there may be a fault. Ignore packs with few games.
Where a large percentage of a pack's games are played by a particular unusual player (a good player, a bad player, a left-hander, etc), this may affect that pack's results.
Histograms show the count of times each pack got shot in each location in each game. Histograms in the Total row shows the count of packs that had each average.
Tiny numbers at the bottom of the bottom row show the minimum, bin size, and maximum of each histogram.";

			return report;
		}

		static void FillDetails(ZRow row, GamePlayer gamePlayer, Color color, double averageScore, double? averageTagRatio = null)
		{
			row.Add(new ZCell(gamePlayer.Score, ChartType.Bar, "N0", color));
			row.Add(BlankZero(gamePlayer.HitsBy, ChartType.Bar, color));
			row.Add(BlankZero(gamePlayer.HitsOn, ChartType.Bar, color));

			if (gamePlayer.HitsOn == 0 && gamePlayer.HitsBy == 0)  // Tag ratio
				row.Add(new ZCell("", color));
			else if (gamePlayer.HitsOn == 0)
				row.Add(new ZCell("\u221e", color));
			else
				row.Add(new ZCell(averageTagRatio == null ? (double)gamePlayer.HitsBy / gamePlayer.HitsOn : averageTagRatio, ChartType.Bar, "P0", color));

			if (averageScore == 0)  // Score ratio
				row.Add(new ZCell("", color));
			else
				row.Add(new ZCell(gamePlayer.Score / averageScore, ChartType.Bar, "P0", color));

			if (gamePlayer.HitsOn == 0 && gamePlayer.HitsBy == 0)  // TR x SR
				row.Add(new ZCell("", color));
			else if (gamePlayer.HitsOn == 0)
				row.Add(new ZCell("\u221e", color));
			else
				row.Add(new ZCell((double)gamePlayer.HitsBy / gamePlayer.HitsOn * gamePlayer.Score / averageScore, ChartType.Bar, "N2", color));

			row.Add(BlankZero(gamePlayer.BaseDestroys, ChartType.Bar, color));
			row.Add(BlankZero(gamePlayer.BaseDenies, ChartType.Bar, color));
			row.Add(BlankZero(gamePlayer.BaseDenied, ChartType.Bar, color));
			row.Add(BlankZero(gamePlayer.YellowCards, ChartType.Bar, color));
			row.Add(BlankZero(gamePlayer.RedCards, ChartType.Bar, color));
		}

		static ZRow AveragesRow(ZoomReport report, string cell1Text)
		{
			ZRow averageRow = new ZRow()
			{
				new ZCell(cell1Text)
			};
			averageRow.Color = default;

			for (int col = averageRow.Count; col < report.Columns.Count; col++)
			{
				double total = 0.0;
				int count = 0;
				string format = "N0";
				foreach (var row in report.Rows)
				{
					if (col < row.Count && row[col].Number != null)
					{
						total += (double)row[col].Number;
						count++;
						if (!string.IsNullOrEmpty(row[col].NumberFormat))
							format = row[col].NumberFormat;
					}
				}
				if (count == 0)
					averageRow.Add(new ZCell());
				else if (format == "N0" && total / count < 10)
					averageRow.Add(new ZCell(total / count, ChartType.Bar, "G2"));
				else
					averageRow.Add(new ZCell(total / count, ChartType.Bar, format));
			}

			return averageRow;
		}

		/// <summary>Append the specified symbol to the StringBuilders. If the current colour has changed, emit <div> and <tspan> or </div> and </tspan> as appropriate.</summary>
		static void ColourSymbol(StringBuilder text, StringBuilder svg, ref Colour currentColour, Colour newColour, string symbol)
		{
			string c = ColorTranslator.ToHtml(newColour.ToDarkColor());

			if (currentColour == Colour.None && newColour != Colour.None)
			{
				svg.Append("<tspan fill=\"");
				svg.Append(c);
				svg.Append("\">");
			}
			else if (currentColour != Colour.None && newColour == Colour.None)
			{
				svg.Append("</tspan>");
			}
			else if (currentColour != newColour)
			{
				svg.Append("</tspan><tspan fill=\"");
				svg.Append(c);
				svg.Append("\">");
			} // else currentColour == newColour: do nothing.

			text.Append(symbol);
			svg.Append(symbol);
			currentColour = newColour;
		}

		// If i > 10000, show i / 1000 + "K". If i > 1E6, show i / 1E6 + "M".
		static string ToK(double i)
		{
			if (Math.Abs(i) < 9999)
				return i.ToString("F0");
			if (Math.Abs(i) < 999999)
				return (i / 1000.0).ToString("F0") + "K";
			if (Math.Abs(i) < 9999999)
				return (i / 1000000.0).ToString("F1") + "M";
			return (i / 1000000.0).ToString("F0") + "M";
		}

		private class WormEvent
		{
			public PointF FromPoint { get; set; }
			public PointF ToPoint { get; set; }
			public GameTeam GameTeam { get; set; }
			public Event Event { get; set; }
		}

		private static void DrawLines(Graphics graphics, float origin, List<Func<Colour, Pen>> colourPens, IOrderedEnumerable<GameTeam> gameTeams, List<WormEvent> wormEvents)
		{
			// Transform wormEvents into arrays of PointF's, one for each team's worm.
			var pointsArrays = new Dictionary<GameTeam, PointF[]>();
			foreach (GameTeam gameTeam in gameTeams)
			{
				var pointsList = wormEvents.Where(we => we.GameTeam == gameTeam).Select(we => we.ToPoint).ToList();
				pointsList.Insert(0, new PointF(0, origin));
				pointsArrays.Add(gameTeam, pointsList.ToArray());
			}

			// Paint the first colour for each team, then the second colour, etc.
			foreach (var f in colourPens)
				foreach (GameTeam gameTeam in gameTeams)
				{
					var pen = f(gameTeam.Colour);
					pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
					graphics.DrawLines(pen, pointsArrays[gameTeam]);
				}
		}

		private static void DrawCircle(Graphics graphics, PointF centre, List<Func<Colour, Pen>> colourPens, Colour colour)
		{
			foreach (var f in colourPens)
			{
				var pen = f(colour);
				var brush = new SolidBrush(pen.Color);
				float radius = pen.Width < 2 ? pen.Width : pen.Width + 2;
				graphics.FillEllipse(brush, centre.X - radius, centre.Y - radius, radius * 2, radius * 2);
			}
		}

		private static PointF Midpoint(PointF point1, PointF point2)
		{
			return new PointF((point1.X + point2.X) / 2, (point1.Y + point2.Y) / 2);
		}

		private static Color Lighten(Color c, int offset)
		{
			return Color.FromArgb(Math.Min(Math.Max(c.R + offset, 0), 255), Math.Min(Math.Max(c.G + offset, 0), 255), Math.Min(Math.Max(c.B + offset, 0), 255));
		}

		/// <summary>Create a chart showing the score of each team over time.</summary>
		public static Bitmap GameWorm(League league, Game game, bool includeSecret)
		{
			var allGameTeams = league.Games(includeSecret).SelectMany(g => g.Teams);
			double highestScore = Math.Max(allGameTeams.Max(gt => gt.Score), 0);
			double lowestScore = Math.Min(allGameTeams.Min(gt => gt.Score), 0);

			float duration = (float)game.ServerGame.EndTime.Subtract(game.Time).TotalSeconds;
			float pixelsPerScore = duration / (float)(highestScore - lowestScore);  // Set so that a chart whose right side ranges from lowestScore to highestScore will be square. Scoring 1 point will move you up this many pixels.
			int height = (int)duration;
			float averageTeamFieldPoints = (float)game.ServerGame.Events.Sum(e => e.Event_Type < 28 ? e.Score : 0) / game.Teams.Count;
			float skew = averageTeamFieldPoints * pixelsPerScore / duration;  // In pixels per second, or pixels per pixel. Set so that a team scoring at the average field point rate will be shown as horizontal.

			if (duration < 2 || height < 2 || float.IsInfinity(skew))
				return null;

			float origin = (float)highestScore * pixelsPerScore - skew * duration;  // This is the Y height of lowestScore on the left edge of the bitmap.
			var bitmap = new Bitmap(height, height);  // Widthwise, 1 pixel = 1 second. We create this as square; we will crop off unused top/bottom parts later.
			bitmap.SetResolution(96, 96);
			var graphics = Graphics.FromImage(bitmap);

			var numberFont = new Font("Verdana", 12);

			graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
			float textHeight = graphics.MeasureString("0", numberFont).Height;

			// Draw "horizontal" (actually skewed) gridlines and labels. 
			var gridPen = new Pen(Color.Gray);
			float dashLength = (float)Math.Sqrt(skew * skew + 1) * 4;  // Dashlength is 4 seconds.
			gridPen.DashPattern = new float[] { dashLength, dashLength * 2 };
			gridPen.DashOffset = dashLength * 2;

			float interval = (float)Math.Pow(10, Math.Floor(Math.Log10(highestScore - lowestScore)));  // Interval will be a round number of points like 100, 1000, 10000, etc.
			for (float i = (float)((Math.Truncate(lowestScore / interval) - 1) * interval); i <= highestScore; i += interval)
			{
				graphics.DrawLine(gridPen, 0, origin - i * pixelsPerScore, bitmap.Width, origin - i * pixelsPerScore + skew * duration);  // "Horizontal" gridline showing score value.
				string caption = ToK(i);
				graphics.DrawString(caption, numberFont, Brushes.Gray, 0, origin - i * pixelsPerScore - (skew < 0 ? 0 : textHeight));
				graphics.DrawString(caption, numberFont, Brushes.Gray, bitmap.Width - graphics.MeasureString(caption, numberFont).Width, origin - i * pixelsPerScore + skew * duration - (skew < 0 ? textHeight : 0));
			}

			// Draw vertical gridlines, once per minute.
			dashLength = interval * pixelsPerScore / 30;
			gridPen.DashPattern = new float[] { dashLength, dashLength * 2 };
			gridPen.DashOffset = 0;

			var minutes = (int)Math.Round(duration / 60);
			for (var i = 0; i < minutes; i++)
				graphics.DrawLine(gridPen, i * 60, 0, i * 60, height);  // Vertical gridline.

			graphics.DrawLine(gridPen, bitmap.Width - 1, 0, bitmap.Width - 1, height); // Last vertical gridline.

			// yMin and yMax are the highest and lowest points on the bitmap we've painted anything. Later, we can crop the bitmap to remove the top and bottom where we never painted anything.
			float yMin = origin - textHeight;  // Initial yMin value is where we'll paint time labels.
			float yMax = origin;

			// Write time labels to the right of vertical gridlines.
			int spacing = minutes < 6 ? 1 : minutes % 2 == 0 ? 2 : minutes % 3 == 0 ? 3 : minutes % 5 == 0 ? 5 : 1;
			for (var i = spacing; i < minutes; i += spacing)
				graphics.DrawString(i.ToString(), numberFont, Brushes.Gray, i * 60, yMin);

			var playerIds = game.ServerGame.Players.Select(p => p.ServerPlayerId).Distinct();
			var playerTeams = new Dictionary<string, GameTeam>();  // Dictionary to let us quickly find a player's team.
			foreach (var id in playerIds)
				if (id != null)
					playerTeams.Add(id, game.Teams.Find(t => t.Players.Exists(gp => gp.PlayerId == game.ServerGame.Players.Find(sp => sp.ServerPlayerId == id).PlayerId)));

			bool teamsByColour = game.Teams.All(t => t.Players.All(p => p.Colour == t.Colour)) && game.Teams.Select(t => t.Colour).Distinct().Count() == game.Teams.Count;  // true if each team has players only of a single colour, and all teams are different colours.

			var wormEvents = new List<WormEvent>();  // A translation of game.ServerGame.Events into a ready-to-render version.

			var currentPoints = new Dictionary<GameTeam, PointF>();  // Most recent X,Y for each team.
			foreach (var gameTeam in game.Teams)
				currentPoints.Add(gameTeam, new PointF(0, origin));

			// Build wormEvents.
			foreach (var thisEvent in game.ServerGame.Events.Where(e => e.Score != 0))
			{
				if (!playerTeams.TryGetValue(thisEvent.ServerPlayerId, out GameTeam gameTeam) && teamsByColour)  // Find gameTeam from ServerPlayerId,
					gameTeam = game.Teams.Find(t => t.Colour == (Colour)(thisEvent.ServerTeamId + 1));  // or by colour.

				if (gameTeam == null)
					continue;

				float x = (float)thisEvent.Time.Subtract(game.Time).TotalSeconds;
				var newPoint = new PointF(x, currentPoints[gameTeam].Y - thisEvent.Score * pixelsPerScore + skew * (x - currentPoints[gameTeam].X));

				wormEvents.Add(new WormEvent()
				{
					FromPoint = currentPoints[gameTeam],
					ToPoint = newPoint,
					GameTeam = gameTeam,
					Event = thisEvent
				});

				currentPoints[gameTeam] = newPoint;
			}

			// Series of colors we're going to paint for a worm line, based on a team's colour. Wide faint lines first; narrow bright lines last.
			var colourPens = new List<Func<Colour, Pen>>()
			{
				colour => new Pen(Color.FromArgb(64, colour.ToSaturatedColor()), 7),
				colour => new Pen(Color.FromArgb(64, colour.ToDarkColor()), 5),
				colour => new Pen(colour.ToSaturatedColor(), 3),
				colour => new Pen(Lighten(colour.ToColor(), 48), 1)
			};

			// Draw "Base destroyed" circles first, so they will get overpainted by lines.
			foreach (var wormEvent in wormEvents.Where(e => e.Event.Event_Type == 31))
				DrawCircle(graphics, Midpoint(wormEvent.FromPoint, wormEvent.ToPoint), colourPens, (Colour)(wormEvent.Event.OtherTeam + 1));

			// Draw the wiggly lines for all teams.
			DrawLines(graphics, origin, colourPens, game.Teams.OrderByDescending(gt => gt.Score), wormEvents);


			foreach (var wormEvent in wormEvents.Where(e => e.Event.Event_Type == 30))  // Base hits.
			{
				var pen = new Pen(((Colour)(wormEvent.Event.OtherTeam + 1)).ToSaturatedColor(), 3);
				graphics.DrawLine(pen, wormEvent.FromPoint, wormEvent.ToPoint);  // Overpaint in the base's colour not the player's colour.
			}

			colourPens.RemoveRange(0, 2);  // Remove the outer faint colors. When we re-draw base hit circles further down, we don't want to draw the faint colors over the top of our wiggly lines.

			var textFont = new Font("Atkinson Hyperlegible Next", 13);
			if (textFont.Name != "Atkinson Hyperlegible Next")
			{
				textFont = new Font("Atkinson Hyperlegible", 13);
				if (textFont.Name != "Atkinson Hyperlegible")
					textFont = new Font("Verdana", 12);
			}

			foreach (var wormEvent in wormEvents)
			{
				Event thisEvent = wormEvent.Event;

				float toY = wormEvent.ToPoint.Y;
				yMin = Math.Min(toY, yMin);
				yMax = Math.Max(toY, yMax);

				if (thisEvent.Event_Type == 31) // Base destroyed.
				{
					// Put a circle on it.
					DrawCircle(graphics, Midpoint(wormEvent.FromPoint, wormEvent.ToPoint), colourPens, (Colour)(thisEvent.OtherTeam + 1));

					var serverPlayer = game.ServerGame.Players.Find(sp => sp.ServerPlayerId == thisEvent.ServerPlayerId);
					if (serverPlayer != null)
					{
						// Show the alias of the player who destroyed the base.
						float aliasWidth = graphics.MeasureString(serverPlayer.Alias, textFont).Width;

						using (var brush = new SolidBrush(wormEvent.GameTeam.Colour.ToDarkColor()))
							if ((yMin == toY && wormEvent.FromPoint.X > aliasWidth) ||  // If this is currently the top team, and there's room,
									wormEvent.ToPoint.X + 3 + aliasWidth > bitmap.Width)  // or there's _not_ room on the right,
								graphics.DrawString(serverPlayer.Alias, textFont, brush, wormEvent.FromPoint.X - aliasWidth, (int)toY);  // write their label above and to the left of the destroy;
							else
							{
								graphics.DrawString(serverPlayer.Alias, textFont, brush, wormEvent.ToPoint.X + 3, (int)((wormEvent.FromPoint.Y + toY) / 2));  // otherwise, draw it to the right.
								yMax = Math.Max((wormEvent.FromPoint.Y + toY) / 2 + textHeight, yMax);
							}
					}
				}
			}

			// Crop unused space off top and/or bottom of bitmap.
			yMin = Math.Max(yMin - 1, 0);
			bitmap = bitmap.Clone(new RectangleF(0, yMin, bitmap.Width, Math.Max(Math.Min(yMax + 2, bitmap.Height) - yMin, 1)), bitmap.PixelFormat);

			int vOffset = numberFont.Name == textFont.Name ? 0 : 1;  // Verdana has different font metrics from Atkinson. If they are both appearing on the same line, offset the Verdana down by one pixel to get it to line up.

			// Write team names and scores in upper left corner.
			if (game.Teams.Count <= 4 && bitmap.Height > game.Teams.Count * textHeight)
			{
				graphics = Graphics.FromImage(bitmap);
				graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
				float nameWidth = 0;

				for (int i = 0; i < game.Teams.Count; i++)
				{
					var leagueTeam = league.LeagueTeam(game.Teams[i]);
					if (leagueTeam != null)
					{
						nameWidth = Math.Max(graphics.MeasureString(leagueTeam.Name + " ", textFont).Width, nameWidth);
						using (var brush = new SolidBrush(game.Teams[i].Colour.ToDarkColor()))
							graphics.DrawString(leagueTeam.Name, textFont, brush, 30, (int)textHeight * i);
					}
				}

				for (int i = 0; i < game.Teams.Count; i++)
					using (var brush = new SolidBrush(game.Teams[i].Colour.ToDarkColor()))
						graphics.DrawString(game.Teams[i].Score.ToString("N0", CultureInfo.CurrentCulture), numberFont, brush, nameWidth + 30, (int)textHeight * i + vOffset);
			}

			return bitmap;
		}

		/// <summary>Within a given row, divide the value in the numerator column by the value in the denominator column and put it into the result column.</summary>
		static void DoRatio(ZoomReport report, ZRow row, string numerator, string denominator, string result)
		{
			double? numeratorValue = report.Cell(row, numerator)?.Number;
			double? denominatorValue = report.Cell(row, denominator)?.Number;
			if (numeratorValue != null && denominatorValue != null && !double.IsInfinity((double)denominatorValue))
				report.Cell(row, result).Number = numeratorValue / denominatorValue;
		}

		// https://stackoverflow.com/questions/470690/how-to-automatically-generate-n-distinct-colors
		static readonly List<Color> boyntonColors = new List<Color>
		{
			Color.FromArgb(32, 32, 255),    // Blue
			Color.FromArgb(255, 0, 0),      // Red
			Color.FromArgb(0, 224, 0),      // Green
			Color.FromArgb(128, 160, 0),    // Yellow
			Color.FromArgb(255, 0, 255),    // Magenta
			Color.FromArgb(128, 128, 128),  // Gray
			Color.FromArgb(128, 0, 0),      // Brown
			Color.FromArgb(255, 128, 128),  // Pink
			Color.FromArgb(255, 128, 0),    // Orange
		};

		static void AddSanityCheckRow(ZoomReport report, League league, Game game, GameTeam team, string message)
		{
			report.Rows.Add(
				new ZRow()
				{
					new ZCell(league.Title),
					new ZCell(game?.LongTitle()) { Hyper = GameHyper(game) },
					team == null ? new ZCell(string.Empty) : new ZCell(league.LeagueTeam(team)?.Name, team.Colour.ToColor()),
					new ZCell(message)
				}
			);
		}

		static void AddSanityCheckRow(ZoomReport report, string teamName, string issue)
		{
			report.Rows.Add(new ZRow() { new ZCell(""), new ZCell(""), new ZCell(teamName), new ZCell(issue) });
		}

		/// <summary>If i is 0, return a cell which has "" as its text (but still 0 as its number). Otherwise return a cell with this number.</summary>
		static ZCell BlankZero(int i, ChartType chartType = default, Color color = default)
		{
			return i == 0 ?
				new ZCell("", color) { Number = 0 } :
				new ZCell(i, chartType, null, color);
		}

		static ZCell DataCell(List<double> dataList, Drops drops, ChartType chartType, string numberFormat)
		{
			var dataCell = new ZCell(0, chartType, numberFormat, default);
			dataCell.Data.AddRange(dataList);
			if (drops != null)
				DropScores(dataList, drops);
			dataCell.Number = dataList.Where(x => !double.IsNaN(x)).DefaultIfEmpty(0).Average();

			return dataCell;
		}

		static ZCell TotalDataCell(List<double> dataList, Drops drops, ChartType chartType, string numberFormat)
		{
			var dataCell = new ZCell(0, chartType, numberFormat, default);
			dataCell.Data.AddRange(dataList);
			if (drops != null)
				DropScores(dataList, drops);
			dataCell.Number = dataList.Where(x => !double.IsNaN(x)).DefaultIfEmpty(0).Sum();

			return dataCell;
		}

		static ZCell TeamCell(LeagueTeam leagueTeam)
		{
			if (leagueTeam == null)
				return new ZCell();

			ZCell teamcell = new ZCell(leagueTeam.Name)
			{
				Hyper = TeamHyper(leagueTeam),
				Tag = leagueTeam
			};
			return teamcell;
		}

		/// <summary>Callback passed to various reports to generate HTML fragment with URL of a game.</summary>
		static string GameHyper(Game game, ReportTemplate rt = null)
		{
			return GameHyper(game.Time, rt != null && rt.OneGamePerPage);
		}

		public static string GameHyper(DateTime time, bool oneGamePerPage)
		{
			return oneGamePerPage ? "game" + time.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture) + ".html" :
				"games" + time.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".html#game" + time.ToString("HHmm", CultureInfo.InvariantCulture);
		}

		static string TeamHyper(LeagueTeam leagueTeam)
		{
			if (leagueTeam == null)
				return "team_not_found.html";
			else
				return "team" + leagueTeam.TeamId.ToString("D2", CultureInfo.InvariantCulture) + ".html";
		}

		static string PlayerHyper(LeagueTeam leagueTeam, LeaguePlayer leaguePlayer)
		{
			return TeamHyper(leagueTeam) + "#player" + leaguePlayer.Id;
		}

		/// <summary>Return the natural log of x. If x is out of bounds, return a "clamped" value instead.</summary>
		static double ClampedLog(double x)
		{
			if (x <= 0)
				return -3;
			else if (double.IsInfinity(x))
				return 3;
			else
				return Math.Log(x);
		}

		static double Erf(double x)
		{
			// Abramowitz, M. and Stegun, I. (1964). _Handbook of Mathematical Functions with Formulas, Graphs, and Mathematical Tables_. p.299.
			// http://people.math.sfu.ca/~cbm/aands/page_299.htm
			// erf(x) = 1 - 1 / (a1*x + a2*x^2 + a3*x^3 + a4*x^4 + a5*x^5 + a6*x^6) + epsilon(x)
			// a1 = 0.0705230784; a2 = 0.0422820123; a3 = 0.0092705272; a4 = 0.0001520143; a5 = 0.0002765672; a6 = 0.0000430638
			// epsilon(x) < 3e-7
			const double a1 = 0.0705230784;
			const double a2 = 0.0422820123;
			const double a3 = 0.0092705272;
			const double a4 = 0.0001520143;
			const double a5 = 0.0002765672;
			const double a6 = 0.0000430638;
			return 1 - Math.Pow(1 + a1 * x + a2 * Math.Pow(x, 2) + a3 * Math.Pow(x, 3) + a4 * Math.Pow(x, 4) + a5 * Math.Pow(x, 5) + a6 * Math.Pow(x, 6), -16);
		}

		/// <summary>Used for t-test. https://en.wikipedia.org/wiki/T-statistic </summary>
		static double tStatistic(double n1, double sum1, double squaredSum1, double n2, double sum2, double squaredSum2)
		{
			double v1 = (squaredSum1 - (sum1 * sum1 / n1)) / (n1 - 1);  // Variance.
			double v2 = (squaredSum2 - (sum2 * sum2 / n2)) / (n2 - 1);
			double sp = Math.Sqrt(((n1 - 1) * v1 + (n2 - 1) * v2) / (n1 + n2 - 2));  //  sp is the pooled standard deviation.
			return (sum1 / n1 - sum2 / n2) / (sp * Math.Sqrt(1.0 / n1 + 1.0 / n2));  // Student's t test statistic.
		}

		public static List<TeamLadderEntry> Ladder(League league, List<Game> games, ReportTemplate rt, bool ignorePoints = false)
		{
			bool ratio = rt.Setting("OrderBy") == "score ratio";
			var ladder = new List<TeamLadderEntry>();

			foreach (LeagueTeam team in league.Teams())  // Create a ladder entry for each League team.
			{
				var playedByThisTeam = league.Played(games, team);
				if (playedByThisTeam.Any())
				{
					var entry = new TeamLadderEntry()
					{
						Team = team
					};

					foreach (GameTeam gameTeam in playedByThisTeam)  // Roll through this team's games.
					{
						Game game = league.Game(gameTeam);

						if (!ratio)
							entry.ScoreList.Add(gameTeam.Score);
						else if (game.TotalScore() != 0)
							entry.ScoreList.Add(gameTeam.Score / game.TotalScore() * game.Teams.Count);

						entry.ZeroedScoreList.Add(gameTeam.GetZeroedScore());

						if (!ignorePoints) entry.Points += gameTeam.Points;
					}

					if (entry.ScoreList.Count > 0)
					{
						entry.Dropped = DropScores(entry.ScoreList, rt.Drops);
						entry.Score = entry.ScoreList.Average();
						entry.ZeroedScore = entry.ZeroedScoreList.Average();
					}

					ladder.Add(entry);
				}
			}

			if (rt.Settings.Contains("ScaleGames"))
				ladder.Sort(new CompareTeamsScaled());
			else
				ladder.Sort();

			return ladder;
		}

		/// <summary>Figure out if this set of games ends in a finals series. It's a finals series if all the teams in the last game are in the second-last game, all the teams in the second-last are in the third-last, etc.</summary>
		static List<Game> Finals(List<Game> games)
		{
			var finals = new List<Game>
			{
				games.Last()
			};
			int current = games.Count - 2;

			bool matched = true;
			while (current >= 0 && matched)
			{
				foreach (var game in finals)
					foreach (var team in game.Teams)  // Check that every team in "game" is in "current". ("current" can be a superset of "game" if e.g. a team has dropped out due to injury.)
						matched &= games[current].Teams.Any(t => t.TeamId == team.TeamId);

				if (matched)  // If all teams in subsequent finals games are in this game,
					finals.Add(games[current]); // add this game to finals.

				current--;
			}

			finals.Sort();

			return finals;
		}

		/// <summary>Returns text description like " from 1-1-2020 to 2/2/2020".</summary>
		static string FromTo(IEnumerable<Game> games, DateTime? from, DateTime? to)
		{
			if (!games.Any())
				return " from " + (from == null ? "(none)" : ((DateTime)from).ToShortDateString()) +
					   " to " + (to == null ? "(none)" : ((DateTime)to).ToShortDateString());

			DateTime first = from ?? DateTime.MinValue;
			first = games.First().Time > first ? games.First().Time : first;
			DateTime last = to ?? DateTime.MaxValue;
			last = games.Last().Time < last ? games.Last().Time : last;

			if (first.Date == last.Date)  // This report is for games on a single day.
				return " for " + first.Date.ToShortDateString();

			return " from " + first.ToShortDateString() + " to " + last.ToShortDateString();  // This report is for games over multiple days.
		}

		static int DropScores<T>(List<T> scores, Drops drops)
		{
			int count = scores.Count();
			if (drops != null)
			{
				scores.Sort();

				int dropBest = drops.DropBest(count);
				int dropWorst = drops.DropWorst(count);

				if (drops.CountAfterDrops(count) < 1 && count > 0)
				{
					T closest = scores[(int)Math.Round(1.0 * dropWorst / (dropBest + dropWorst) * (count - 1))];
					scores.Clear();
					scores.Add(closest);
					return count - scores.Count;
				}

				if (dropBest > 0)
					scores.RemoveRange(count - dropBest, dropBest);

				if (dropWorst > 0)
					scores.RemoveRange(0, dropWorst);
			}
			return count - scores.Count;
		}

		static void AddAverageAndDrops(League league, ZRow row, Drops drops, List<double> scoresList, List<double> pointsList, List<double> hitsList, bool isDecimal)
		{
			int count = scoresList.Count;

			DropScores(scoresList, drops);
			DropScores(pointsList, drops);
			row.Add(new ZCell(scoresList.Average(), ChartType.Bar, isDecimal ? "N1" : "N0"));  // average game score
			if (hitsList != null && hitsList.Count() > 0)
				row.Add(new ZCell(hitsList.Average(), ChartType.Bar, isDecimal ? "N1" : "N0")); // average hits
			if (league.IsPoints())
				row.Add(new ZCell(pointsList.Sum(), ChartType.None, "N0"));  // total points
			if (scoresList.Count < count)
				row.Add(new ZCell(count - scoresList.Count, ChartType.None, "N0"));  // games dropped
			else
				row.Add(new ZCell());  // games dropped
		}

		static void AddAverageAndDrops(League league, ZRow row, Drops drops, List<double> scoresList, List<double> pointsList, bool isDecimal)
		{
			int count = scoresList.Count;

			DropScores(scoresList, drops);
			DropScores(pointsList, drops);
			row.Add(new ZCell(scoresList.Average(), ChartType.Bar, isDecimal ? "N1" : "N0"));  // average game score
			if (league.IsPoints())
				row.Add(new ZCell(pointsList.Sum(), ChartType.None, "N0"));  // total points
			if (scoresList.Count < count)
				row.Add(new ZCell(count - scoresList.Count, ChartType.None, "N0"));  // games dropped
			else
				row.Add(new ZCell());  // games dropped
		}

		/// <summary>Return the team's rank in this game (if any).</summary>
		static int Rank(Game game, LeagueTeam team)
		{
			return game == null ? -1 : game.Teams.FindIndex(t => t.TeamId == team.TeamId) + 1;
		}

		static void SortGridReport(League league, ZoomReport report, ReportTemplate rt, List<Game> games, int averageCol, int pointsCol, bool reversed, int hitsCol = 0, bool ignorePoints = false)
		{
			switch (rt.ReportType)
			{
				case ReportType.GameGrid:
				case ReportType.GameGridCondensed:
					report.Rows.Sort(delegate (ZRow x, ZRow y)
									{
										double? result = 0;

										if (league.IsPoints(games) && !ignorePoints)
										{
											if (x.Count <= pointsCol || x[pointsCol].Number == null)
												return 1;
											if (y.Count <= pointsCol || y[pointsCol].Number == null)
												return -1;

											result = y[pointsCol].Number - x[pointsCol].Number;
										}
										if (result == 0)
										{
											if (x.Count <= averageCol || x[averageCol].Number == null)
												return 1;
											if (y.Count <= averageCol || y[averageCol].Number == null)
												return -1;

											result = y[averageCol].Number - x[averageCol].Number;
										}
										if (result == 0 && hitsCol > 0)
										{
											if (x.Count <= hitsCol || x[hitsCol].Number == null)
												return 1;
											if (y.Count <= hitsCol || y[hitsCol].Number == null)
												return -1;

											result = y[hitsCol].Number - x[hitsCol].Number;
										}
										return Math.Sign(result ?? 0);
									}
								);
					break;
				case ReportType.AscensionGrid:
					report.AddColumn(new ZColumn("Last game index"));
					foreach (ZRow row in report.Rows)
					{
						for (int col = Math.Min(averageCol, row.Count()) - 1; col >= 0; col--)
							if (col >= 0 && row[col].Number != null)
							{
								row.Add(new ZCell(col, ChartType.None, "N0"));
								break;
							}
					}

					try
					{  // Sort by comparing teams' score in the last game they played each other.
						report.Rows.Sort(delegate (ZRow x, ZRow y)
							{
								int lastx = (int)x.Last().Number;  // Index of x's last game, as a cell in this row.
								int lasty = (int)y.Last().Number;  // Index of y's last game, as a cell in this row.

								int xRank = Rank((Game)report.Columns[lastx].Tag, (LeagueTeam)x[1].Tag);
								int yRank = Rank((Game)report.Columns[lasty].Tag, (LeagueTeam)y[1].Tag);

								int result = Math.Sign(lasty - lastx);
								if (result == 0)
									result = Math.Sign(xRank - yRank);

								if (!(xRank == 1) && !(yRank == 1))
									return result;
								else if (xRank == 1 && yRank == 1)
									return -result;
								else if (xRank == 1)
									return -1;
								else // yRank == 1
									return +1;
							}
						);
					}
					catch
					{  // If the above produces an ambiguous result, sort teams by whichever one played last.
						report.Rows.Sort(delegate (ZRow x, ZRow y)
							{
								int result = Math.Sign((double)y.Last().Number - (double)x.Last().Number);
								return result == 0 ? Math.Sign((double)y[(int)y.Last().Number].Number - (double)x[(int)x.Last().Number].Number) : result;
							}
						);
					}

					report.RemoveColumn(report.Columns.Count - 1);  // Last game index
					break;

				case ReportType.Pyramid:
				case ReportType.PyramidCondensed:
					PyramidComparer pc = new PyramidComparer
					{
						Columns = report.Columns,
						Reversed = reversed,
						IsPoints = (league.IsPoints(games) && !ignorePoints) || rt.ReportType == ReportType.PyramidCondensed
					};
					pc.Setup(report);
					try
					{
						report.Rows.Sort(pc);
					}
					catch
					{
						report.Title += "...";
					}

					pc.DoColor(report);
					pc.Cleanup();

					break;
			}

			for (int i = 0; i < report.Rows.Count; i++)
				report.Rows[i][0].Number = i + 1;

			report.Title = ReportTitle(rt.ReportType == ReportType.AscensionGrid ? "Ascension" :
									   rt.ReportType == ReportType.Pyramid ? "Pyramid" :
																			   "Games", league, rt);
		}

		/// <summary>Return a title suitable for use at the top of a report. Remove duplicated words where appropriate.</summary>
		static string ReportTitle(string reportName, League league, ReportTemplate rt)
		{
			string templateName = rt.Title;
			if (!string.IsNullOrEmpty(templateName))
				return templateName;

			string group = rt.Setting("Group");
			if (string.IsNullOrEmpty(group))
				return Utility.JoinWithoutDuplicate(league?.Title, reportName);
			else
				return league?.Title + " " + Utility.JoinWithoutDuplicate(group, reportName);
		}

		static ZoomReport FinishReport(ZoomReport report, IEnumerable<Game> games, ReportTemplate rt)
		{
			report.Title += FromTo(games, rt.From, rt.To);

			if (!games.Any())
			{
				if (rt.From == null && rt.To == null)
					report.Description += " No games were found.";
				else
					report.Description += " No games were found " + FromTo(games, rt.From, rt.To) + ".";
			}

			if (rt.Settings.Contains("Description"))
			{
				if (rt.From != null && rt.To != null)
					report.Description += " The report has been limited to games " + FromTo(games, rt.From, rt.To) + ".";
				else if (rt.From != null && games.Any())
					report.Description += " The report has been limited to games after " + games.First().Time.ToShortDateString() + ".";
				else if (rt.To != null && games.Any())
					report.Description += " The report has been limited to games before " + games.Last().Time.ToShortDateString() + ".";

				string group = rt.Setting("Group");
				if (!string.IsNullOrEmpty(group))
					report.Description += " The report has been limited to games with title \"" + group + "\".";
			}

			return report;
		}

		static ZoomReport WithDescription(ZoomReport report, string description)
		{
			report.Description = description;
			return report;
		}

		private class ListViewItemConverter : JsonConverter
		{
			public override bool CanConvert(Type objectType)
			{
				return objectType == typeof(System.Windows.Forms.ListViewItem);
			}

			public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
			{
				return null;
			}

			public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
			{
				writer.WriteStartObject();
				writer.WriteEndObject();
			}
		}

		/// <summary>If this game doesn't have detailed events loaded, try to load them from JSON log file.</summary>
		public static bool EnsureEvents(string logPath, League league, Game game)
		{
			if (game.ServerGame?.Events?.Any() ?? false)
				return true;  // Game is already loaded.

			if (string.IsNullOrEmpty(logPath))
				return false;

			string fileName = Path.Combine(logPath, "json", "game" + game.Time.ToString("yyyy-MM-ddTHH_mm_ss") + ".json");

			try
			{
				string text = File.ReadAllText(fileName);
				var sg = JsonConvert.DeserializeObject<ServerGame>(text, new ListViewItemConverter());

				game.ServerGame = sg;
				sg.League = league;
				sg.Game = game;
				if (sg.Events.Any())
				{
					var duration = sg.Events.Last().Time.Subtract(game.Time);
					if (duration.Seconds > 54)  // If this game time appears to be a few seconds short of a whole number of minutes, it probably _is_ a whole number of minutes, but no events occurred in the last few seconds,
						duration = TimeSpan.FromMinutes(Math.Round(duration.TotalMinutes));  // so round up.
					sg.EndTime = game.Time + duration;
				}

				game.ReplacePlayers();
			}
			catch
			{
				return false;
			}

			return true;
		}
	}

	class PyramidComparer : IComparer<ZRow>
	{
		public List<ZColumn> Columns { get; set; }
		/// <summary>Set this to true if the last column is rank -- larger ranks should be sorted lower.</summary>
		public bool Reversed { get; set; }
		public bool IsPoints { get; set; }

		List<string> groups;
		int lastGameIndex;
		int lastGroupIndex;
		int averageScoreIndex;
		int averagePointsIndex;
		int previousScoreIndex;
		int previousPointsIndex;

		public void Setup(ZoomReport report)
		{
			groups = Columns.Select(c => c.GroupHeading).Distinct().ToList();

			int lastCol = Columns.Count() - 1;
			lastGameIndex = lastCol + 1;
			lastGroupIndex = lastCol + 2;
			averageScoreIndex = lastCol + 3;
			averagePointsIndex = lastCol + 4;
			previousScoreIndex = lastCol + 5;
			previousPointsIndex = lastCol + 6;

			report.AddColumn(new ZColumn("Last game index"));
			report.AddColumn(new ZColumn("Last group index"));
			report.AddColumn(new ZColumn("Group av score"));
			report.AddColumn(new ZColumn("Group av points"));
			report.AddColumn(new ZColumn("Previous av score"));
			report.AddColumn(new ZColumn("Previous av points"));

			foreach (ZRow row in report.Rows)
			{
				int lastGame = LastGame(row, lastCol);
				while (row.Count < lastCol)
					row.Add(new ZCell());  // Pad to end of row.

				row.Add(new ZCell(lastGame));

				string lastGroup = Columns[lastGame].GroupHeading;
				var groupIndex = groups.IndexOf(lastGroup);
				string previousGroup = (groupIndex > 0) ? groups[groupIndex - 1] : null;
				row.Add(new ZCell(groups.IndexOf(lastGroup)));


				CalcRoundScores(row, lastCol, lastGroup, out double averageScore, out double averagePoints);
				row.Add(new ZCell(averageScore));
				row.Add(new ZCell(averagePoints));

				if (previousGroup != null)
					CalcRoundScores(row, lastCol, previousGroup, out averageScore, out averagePoints);
				row.Add(new ZCell(averageScore));
				row.Add(new ZCell(averagePoints));
			}
		}

		void CalcRoundScores(ZRow row, int lastCol, string group, out double averageScore, out double averagePoints)
		{
			int totalScore = 0;
			double totalPoints = 0.0;
			int scoreCount = 0;

			for (int i = 0; i <= lastCol; i++)
				if (Columns[i].GroupHeading == group && row[i].Number.HasValue)
				{
					if (Columns[i].Text == "Points" || Columns[i].Text == "Rank")
						totalPoints += (double)row[i].Number;
					else
					{
						totalScore += (int)row[i].Number;
						scoreCount++;
					}
				}

			if (scoreCount == 0)
			{
				averageScore = double.MinValue;
				averagePoints = double.MinValue;
			}
			else
			{
				averageScore = totalScore / scoreCount;
				averagePoints = totalPoints / scoreCount;
			}
		}

		public void Cleanup()
		{
			for (int i = Columns.Count - 1; i >= lastGameIndex; i--)
				Columns.RemoveAt(i);
		}

		int LastGame(ZRow row, int lastCol)
		{
			int col = lastCol;

			while (col > 0 && (col >= Columns.Count || Columns[col].Text == "Average" || Columns[col].Text == "Points"))
				col--;

			while (col > 0 && row[col].Number == null)
				col--;

			return col;
		}

		public int Compare(ZRow x, ZRow y)
		{
			int xLast = (int)x[lastGroupIndex].Number;
			int yLast = (int)y[lastGroupIndex].Number;

			if (xLast == yLast)  // These teams' last games are in the same round.
			{
				if (IsPoints && y[averagePointsIndex].Number != x[averagePointsIndex].Number)
					return (Reversed ? -1 : 1) * Math.Sign((double)(y[averagePointsIndex].Number - x[averagePointsIndex].Number));  // Compare their last round average points.
				else if (y[averageScoreIndex].Number != null && x[averageScoreIndex].Number != null)
					return Math.Sign((double)(y[averageScoreIndex].Number - x[averageScoreIndex].Number));  // Points were an exact match? Try scores.
				else
					return 0;
			}
			else
			{
				if (xLast == yLast + 1 && (groups[xLast].Contains("repechage") || groups[xLast].Contains("repêchage")))  // x's last game is a repechage.
				{
					if (IsPoints && y[averagePointsIndex].Number != x[previousPointsIndex].Number)
						return (Reversed ? -1 : 1) * Math.Sign((double)(y[averagePointsIndex].Number - x[previousPointsIndex].Number));  // Compare their previous round average points.
					else if (y[averageScoreIndex].Number != null && x[previousScoreIndex].Number != null)
						return Math.Sign((double)(y[averageScoreIndex].Number - x[previousScoreIndex].Number));  // Points were an exact match? Try scores.
				}

				if (xLast + 1 == yLast && (groups[yLast].Contains("repechage") || groups[yLast].Contains("repêchage")))  // y's last game is a repechage.
				{
					if (IsPoints && y[previousPointsIndex].Number != x[averagePointsIndex].Number)
						return (Reversed ? -1 : 1) * Math.Sign((double)(y[previousPointsIndex].Number - x[averagePointsIndex].Number));  // Compare their previous round average points.
					else if (y[previousScoreIndex].Number != null && x[averageScoreIndex].Number != null)
						return Math.Sign((double)(y[previousScoreIndex].Number - x[averageScoreIndex].Number));  // Points were an exact match? Try scores.
				}

				return yLast - xLast;  // Whoever survived longest ranks highest.
			}
		}

		// Mark alternate rounds in slightly different background colours.
		public void DoColor(ZoomReport report)
		{
			foreach (ZRow row in report.Rows)
				for (int i = 0; i < row.Count && i < Columns.Count && groups.IndexOf(Columns[i].GroupHeading) <= (int)row[lastGroupIndex].Number; i++)
					if (!string.IsNullOrEmpty(Columns[i].GroupHeading) && groups.IndexOf(Columns[i].GroupHeading) % 2 == 0 && row[i].Color == Color.Empty)
						row[i].Color = Color.FromArgb(0x20, 0x80, 0x80, 0xFF);
		}
		#region Old code
		/*
			class PyramidComparerOld: IComparer<ZRow>
			{
				// This version of PyramidComparer attempts to figure out which games are in which round by itself, but I never got it working.
				// The in-use version relies on the user labeling the rounds.
				public HashSet<int> PyramidSet = new HashSet<int>();

				public int Compare(ZRow x, ZRow y)
				{
					int lastx = LastGame(x);
					int lasty = LastGame(y);
					HashSet<int> xySet = new HashSet<int>();
					for (int i = Math.Min(lastx, lasty); i < Math.Max(lastx, lasty); i++)
						xySet.Add(i);

					if (PyramidSet.IsSupersetOf(xySet))  // These teams' last games are in the same round.
						return Math.Sign((double)(y[lasty].Number - x[lastx].Number));  // Compare their last scores.
					else
						return lasty - lastx;  // Whoever survived longest ranks highest.
				}

				// Mark alternate rounds in slightly different background colours.
				public void DoColor(League league, ZoomReport report)
				{
					int step = league.IsPoints() ? 2 : 1;

					foreach (ZRow row in report.Rows)
					{
						int last = LastGame(row);

						while (PyramidSet.Contains(last) && last < row.Count - 1)
							last++;  // Move last out to the end of this round (or repechage).

						bool even = false;
						int col = 2;

						while (col <= last)
						{
							if (even && row[col].Color == Color.Empty)
								row[col].Color = Color.FromArgb(0xF0, 0xF0, 0xFF);

							if (!PyramidSet.Contains(col))
							{
								even = !even;
								col += step;  // Move j out to the end of this round (or repechage).
							}
							else
								col++;
						}
					}
				}

				// An element in PyramidSet is set if teams in this game do _not_ play in the next game; i.e. this game and the next are likely part of the same round.
				public void Populate(League league, ZoomReport report)
				{
					int step = league.IsPoints() ? 2 : 1;

					int col = 2;
					if (report.Rows.Count > 1)
						while (col < report.Rows[1].Count - step)
						{
							bool found = false;
							foreach (ZRow row in report.Rows)
								if (row[col].Number != null && row[col + step].Number != null)
								{
									found = true;
									break;
								}

							if (!found)
								for (int i = 0; i <= step; i++)
									PyramidSet.Add(col + i);

							col += step + 1;
						}
				}
			}
		*/
		#endregion
	}
}
