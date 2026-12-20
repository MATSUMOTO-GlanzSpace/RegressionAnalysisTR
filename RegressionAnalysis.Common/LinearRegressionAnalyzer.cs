using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;
using MathNet.Numerics.LinearAlgebra.Factorization;
using MathNet.Numerics.Statistics;
using MathNet.Numerics.Distributions;
using static RegressionAnalysis.Common.DataTableHelpers;

namespace RegressionAnalysis.Common
{
	/// <summary>
	/// 線形回帰分析の係数・標準化偏回帰係数・影響順・p値・決定係数を表す結果クラス
	/// 重回帰分析の場合にはVIFを含む
	/// </summary>
	public class LinearRegressionResult
	{
		/// <summary>
		/// カラム情報クラス
		/// </summary>
		public class ColumnInfo
		{
			// 数値カラムかどうか
			public bool IsNumeric { get; set; }

			// 書式文字列
			private string? _format;
			// 書式文字列プロパティ
			public string? Format
			{
				get => _format;
				set
				{
					_format = value;
					// 書式が設定されている場合、DataTypeはstringにする
					_dataType = IsNumeric && !string.IsNullOrEmpty(_format) ? typeof(string)
							  : IsNumeric ? typeof(double) : typeof(string);
				}
			}
			// データ型
			private Type _dataType;
			// データ型プロパティ
			public Type DataType
			{
				get => _dataType;
				set
				{
					_dataType = value;
					// DataTypeがstring以外ならFormatをnullに
					if (IsNumeric && _dataType != typeof(string)) _format = null;
				}
			}

			/// <summary>
			/// ColumnInfo クラスの新しいインスタンスを初期化します。
			/// </summary>
			/// <param name="isNumeric">数値カラムかどうか</param>
			/// <param name="format">数値カラムの場合の書式文字列（例: "E4"、"F2" など）</param>
			public ColumnInfo(bool isNumeric, string? format = null)
			{
				IsNumeric = isNumeric;
				Format = format;
				_dataType = (IsNumeric && !string.IsNullOrEmpty(format)) ? typeof(string)
						  : (IsNumeric ? typeof(double) : typeof(string));
			}
		}

		// カラム名をキーとする連想配列でカラム情報を保持
		public Dictionary<string, ColumnInfo> Columns { get; } = new()
		{
			{ "変数名", new ColumnInfo(false) },
			{ "回帰係数", new ColumnInfo(true, LinearRegressionAnalyzer.NumericFormat.RegressionCoefficient) },
			{ "標準化偏回帰係数", new ColumnInfo(true, LinearRegressionAnalyzer.NumericFormat.StandardizedCoefficient) },
			{ "影響順", new ColumnInfo(true) },
			{ "VIF", new ColumnInfo(true, LinearRegressionAnalyzer.NumericFormat.Vif) },
			{ "片側p値", new ColumnInfo(true, LinearRegressionAnalyzer.NumericFormat.PValueOneSided) },
			{ "両側p値", new ColumnInfo(true, LinearRegressionAnalyzer.NumericFormat.PValueTwoSided) }
		};

		// 変数ごとの統計情報を保持するDataTable
		public DataTable VariableStats { get; set; }
		// 決定係数
		public double RSquared { get; set; }
		// 補正決定係数
		public double AdjustedRSquared { get; set; }

		/// <summary>
		/// LinearRegressionResult クラスの新しいインスタンスを初期化します。
		/// </summary>
		public LinearRegressionResult()
		{
			VariableStats = new DataTable();
			// カラム情報に基づき、VariableStatsのカラムを作成
			foreach (var kv in Columns)
				VariableStats.Columns.Add(kv.Key, kv.Value.DataType);
		}

		/// <summary>
		/// 指定したカラム名に対応するカラム情報を取得します。
		/// </summary>
		/// <param name="columnName">カラム名</param>
		public ColumnInfo? GetColumnInfo(string columnName)
			=> Columns.TryGetValue(columnName, out var info) ? info : null;
	}

	/// <summary>
	/// 線形回帰分析を実行し、変数名・回帰係数・標準化偏回帰係数・影響順・p値・VIF・決定係数を持つ結果インスタンスを返します。
	/// </summary>
	/// <param name="responseTable">目的変数（従属変数）のDataTable（1列のみ）</param>
	/// <param name="predictorTable">説明変数（独立変数）のDataTable（各列が変数）</param>
	/// <returns>回帰係数・VIF・p値・決定係数などを含む LinearRegressionResult インスタンス</returns>
	/// <remarks>
	/// このメソッドは、与えられたデータテーブルから線形回帰分析を行い、
	/// ・定数項および各説明変数の回帰係数
	/// ・各変数のVIF（定数項はNaN）
	/// ・各変数の片側/両側p値
	/// ・決定係数および補正決定係数
	/// を含む結果を返します。
	/// 欠損値や非数値データが含まれる場合は例外をスローします。
	/// </remarks>
	public class LinearRegressionAnalyzer
	{
		/// <summary>
		/// 数値カラム用書式属性
		/// </summary>
		public class NumericColumnFormat
		{
			// 回帰係数書式
			public string? RegressionCoefficient { get; set; } = "E4";
			// 標準化偏回帰係数書式
			public string? StandardizedCoefficient { get; set; } = "E4";
			// VIF書式
			public string? Vif { get; set; } = "E4";
			// 片側p値書式
			public string? PValueOneSided { get; set; } = "E4";
			// 両側p値書式
			public string? PValueTwoSided { get; set; } = "E4";
		}

		// 数値カラム用書式属性
		public static NumericColumnFormat NumericFormat { get; set; } = new();

		/// <summary>
		///	データテーブルの数値チェック
		/// </summary>
		/// <param name="table"></param>
		/// <exception cref="ArgumentException"></exception>
		private static void CheckDataTableNumeric(DataTable table)
		{
			// 各セルをチェック
			for (int col = 0; col < table.Columns.Count; col++)
			{
				// 各行をチェック
				for (int row = 0; row < table.Rows.Count; row++)
				{
					// 欠損値のチェック
					if (table.Rows[row].IsNull(col) || string.IsNullOrWhiteSpace(table.Rows[row][col]?.ToString()))
						throw new ArgumentException($"{table.TableName}の{row + 1}行{table.Columns[col].ColumnName}列に欠損値（nullまたは空文字）が含まれています。");
					var value = table.Rows[row][col]?.ToString();
					// 数値のチェック
					if (!double.TryParse(value, out double number) || !double.IsFinite(number))
						throw new ArgumentException($"{table.TableName}の{row + 1}行{table.Columns[col].ColumnName}列の値 '{value}' は有限の数値として読み込めません。");
				}
			}
		}

		/// <summary>
		/// 中心化・正規化した説明変数のQR分解を係数、VIF、標準誤差に共有する。
		/// </summary>
		private static (double[] Coefficients, double[] Vifs, double[] StandardErrorFactors,
			double ResidualSumOfSquares, double TotalSumOfSquares) CalcRegression(
			double[][] predictors, double[] response, DataTable predictorTable, double[] standardDeviations)
		{
			// データ数・変数数の取得
			int n = response.Length;
			int k = predictorTable.Columns.Count;
			double rootDegrees = Math.Sqrt(n - 1);
			var means = new double[k];
			var scales = new double[k];
			var matrix = DenseMatrix.Create(n, k, 0);
			// 説明変数の中心化・正規化
			for (int j = 0; j < k; j++)
			{
				means[j] = predictors.Select(row => row[j]).Average();
				scales[j] = standardDeviations[j] * rootDegrees;
				if (!double.IsFinite(means[j]) || !double.IsFinite(scales[j]) || scales[j] == 0)
					throw new ArgumentException($"説明変数 '{predictorTable.Columns[j].ColumnName}' は定数または数値範囲外のため分析できません。");
				for (int i = 0; i < n; i++)
					matrix[i, j] = (predictors[i][j] - means[j]) / scales[j];
			}
			// QR分解を行い、Rの対角成分の絶対値が小さい場合はランク不足と判定する。
			var qr = matrix.QR(QRMethod.Thin);
			var r = qr.R;
			// 各列のノルムを1に揃えた上で、機械精度に基づきランク不足を判定する。
			double tolerance = Math.Max(n, k) * 2.2204460492503131e-16;
			for (int j = 0; j < k; j++)
			{
				if (!double.IsFinite(r[j, j]) || Math.Abs(r[j, j]) <= tolerance)
					throw new ArgumentException("説明変数に完全な共線性、または数値精度では区別できない共線性があります。変数を見直してください。");
			}
			// 目的変数の中心化・正規化
			double responseMean = response.Average();
			var centeredResponse = DenseVector.OfArray(response.Select(value => value - responseMean).ToArray());
			var normalizedCoefficients = qr.Solve(centeredResponse);
			var residuals = centeredResponse - matrix * normalizedCoefficients;
			double residualSumOfSquares = residuals.DotProduct(residuals);
			double totalSumOfSquares = centeredResponse.DotProduct(centeredResponse);
			// 標準化した回帰係数を元のスケールに戻す
			var coefficients = new double[k + 1];
			coefficients[0] = responseMean;
			for (int j = 0; j < k; j++)
			{
				coefficients[j + 1] = normalizedCoefficients[j] / scales[j];
				coefficients[0] -= means[j] * coefficients[j + 1];
			}

			// 正規化した各列のVIFは (R^T R)^-1 の対角成分。
			var vifs = new double[k];
			var factors = new double[k + 1];
			for (int j = 0; j < k; j++)
			{
				var unit = new double[k];
				unit[j] = 1;
				vifs[j] = SolveTransposeSquaredNorm(r, unit);
				factors[j + 1] = Math.Sqrt(vifs[j]) / scales[j];
			}
			// 定数項の標準誤差は、(1/n + x̄^T (X^T X)^-1 x̄) の平方根
			var interceptVector = new double[k];
			for (int j = 0; j < k; j++)
				interceptVector[j] = means[j] / scales[j];
			factors[0] = Math.Sqrt(1.0 / n + SolveTransposeSquaredNorm(r, interceptVector));

			// 計算結果の有限性チェック
			if (coefficients.Any(value => !double.IsFinite(value)) || vifs.Any(value => !double.IsFinite(value)) ||
				factors.Any(value => !double.IsFinite(value)) || !double.IsFinite(residualSumOfSquares) ||
				!double.IsFinite(totalSumOfSquares))
				throw new ArgumentException("数値の範囲または精度を超えたため、回帰分析を計算できません。データの尺度や説明変数を見直してください。");
			// 結果を返す
			return (coefficients, vifs, factors, residualSumOfSquares, totalSumOfSquares);
		}

		// R^T z = b を前進代入で解き、||z||^2 を返す。
		private static double SolveTransposeSquaredNorm(Matrix<double> r, double[] b)
		{
			var solution = new double[b.Length];
			double squaredNorm = 0;
			// 前進代入で R^T z = b を解く
			for (int i = 0; i < b.Length; i++)
			{
				double value = b[i];
				for (int j = 0; j < i; j++)
					value -= r[j, i] * solution[j];
				solution[i] = value / r[i, i];
				squaredNorm += solution[i] * solution[i];
			}
			return squaredNorm;
		}

		/// <summary>
		/// 補正決定係数の計算
		/// </summary>
		/// <param name="r2">決定係数</param>
		/// <param name="n">データ数</param>
		/// <param name="k">変数数</param>
		/// <returns>補正決定係数</returns>
		private static double CalcAdjustedRSquared(double r2, int n, int k)
		{
			// 補正決定係数の計算式: 1 - (1 - R^2) * (n - 1) / (n - k - 1)
			return 1 - (1 - r2) * (n - 1) / (n - k - 1);
		}

		/// <summary>
		/// 片側p値の計算
		/// </summary>
		/// <param name="t">t値</param>
		/// <param name="degreesOfFreedom">自由度</param>
		/// <returns>片側p値</returns>
		private static double CalcOneSidedPValue(double t, int degreesOfFreedom)
		{
			// Student's t分布を使用して片側p値を計算
			var dist = new StudentT(0, 1, degreesOfFreedom);
			return dist.CumulativeDistribution(-Math.Abs(t));
		}

		/// <summary>
		/// 片側p値の最小表示値
		/// </summary>
		private const double MinDisplayPValue = 1e-308;

		/// <summary>
		/// p値をフォーマットする
		/// </summary>
		/// <param name="value">p値</param>
		/// <returns>フォーマットされたp値の文字列</returns>
		private static string FormatPValue(double value)
		{
			return value > 0 && value < MinDisplayPValue
				? "< 1e-308"
				: value.ToString("E4");
		}

		/// <summary>
		/// t値の計算
		/// </summary>
		/// <param name="coefficient">回帰係数</param>
		/// <param name="standardError">標準誤差</param>
		/// <returns>t値</returns>
		private static double CalcTValue(double coefficient, double standardError)
		{
			// 標準誤差が0の場合は、t値を無限大に設定（片側p値は0になる）
			return coefficient / standardError;
		}

		/// <summary>
		/// 線形回帰分析を実行し、変数名・回帰係数・標準化偏回帰係数・影響順・p値・VIF・決定係数を持つ結果インスタンスを返します。
		/// </summary>
		/// <param name="responseTable">目的変数（従属変数）のDataTable（1列のみ）</param>
		/// <param name="predictorTable">説明変数（独立変数）のDataTable（各列が変数）</param>
		/// <returns>回帰係数・標準化偏回帰係数・影響順・VIF・p値・決定係数などを含む LinearRegressionResult インスタンス</returns>
		/// <remarks>
		/// このメソッドは、与えられたデータテーブルから線形回帰分析を行い、
		/// ・定数項および各説明変数の回帰係数
		/// ・各説明変数の標準化偏回帰係数および影響順
		/// ・各変数のVIF（定数項はNaN）
		/// ・各変数の片側/両側p値
		/// ・決定係数および補正決定係数
		/// を含む結果を返します。
		/// 欠損値、非有限値、定数の説明変数、数値的にランク不足の説明変数がある場合は例外をスローします。
		/// </remarks>
		public static LinearRegressionResult Analyze(DataTable responseTable, DataTable predictorTable)
		{
			// 入力データの数値チェック（欠損値・非数値があれば例外）
			CheckDataTableNumeric(responseTable);
			CheckDataTableNumeric(predictorTable);

			// データ数・変数数・自由度の取得
			int n = responseTable.Rows.Count;
			int k = predictorTable.Columns.Count;
			int df = n - k - 1;
			if (responseTable.Columns.Count != 1 || k == 0 || predictorTable.Rows.Count != n)
				throw new ArgumentException("目的変数は1列、説明変数は1列以上とし、両テーブルの行数を一致させてください。");
			if (df <= 0)
				throw new ArgumentException("標準誤差の計算には、データ数が説明変数の数より2以上多い必要があります。");

			// 説明変数のジャグ配列化
			var predictorsJagged = ToJaggedArray(predictorTable);

			// 目的変数の配列取得
			var response = responseTable.AsEnumerable().Select(r => Convert.ToDouble(r[0])).ToArray();
			double responseStandardDeviation = response.StandardDeviation();
			var predictorStandardDeviations = Enumerable.Range(0, k)
				.Select(i => predictorsJagged.Select(row => row[i]).ToArray().StandardDeviation())
				.ToArray();
			var regression = CalcRegression(predictorsJagged, response, predictorTable, predictorStandardDeviations);
			var coefficients = regression.Coefficients;

			// 決定係数・補正決定係数の計算
			var r2 = 1 - regression.ResidualSumOfSquares / regression.TotalSumOfSquares;
			var adjR2 = CalcAdjustedRSquared(r2, n, k);

			// 結果格納用インスタンスの生成
			var result = new LinearRegressionResult();

			// QR分解から得られた係数に残差標準偏差を掛ける
			var se = regression.StandardErrorFactors.Select(factor => factor * Math.Sqrt(regression.ResidualSumOfSquares / df)).ToArray();

			// 必須カラム情報の取得（なければ例外）
			var colInfo = new VariableStatColumnInfo
			{
				Coefficient = result.GetColumnInfo("回帰係数") ?? throw new InvalidOperationException("回帰係数カラム情報が見つかりません。"),
				StandardizedCoefficient = result.GetColumnInfo("標準化偏回帰係数") ?? throw new InvalidOperationException("標準化偏回帰係数カラム情報が見つかりません。"),
				ImpactOrder = result.GetColumnInfo("影響順") ?? throw new InvalidOperationException("影響順カラム情報が見つかりません。"),
				Vif = result.GetColumnInfo("VIF") ?? throw new InvalidOperationException("VIFカラム情報が見つかりません。"),
				PValueOneSided = result.GetColumnInfo("片側p値") ?? throw new InvalidOperationException("片側p値カラム情報が見つかりません。"),
				PValueTwoSided = result.GetColumnInfo("両側p値") ?? throw new InvalidOperationException("両側p値カラム情報が見つかりません。")
			};

			// VariableStatリストを作成
			var stats = new List<VariableStat>
			{
				// 定数項（切片）
				new() {
					VariableName = "定数項",
					Coefficient = coefficients[0],
					Vif = double.NaN,	// 定数項のVIFはNaN
					PValueOneSided = CalcOneSidedPValue(CalcTValue(coefficients[0], se[0]), df),
					PValueTwoSided = 2 * CalcOneSidedPValue(CalcTValue(coefficients[0], se[0]), df)
				}
			};
			// 各説明変数
			for (int i = 0; i < predictorTable.Columns.Count; i++)
			{
				// インデックス調整（coefficientsとseは定数項分ずれている）
				int idx = i + 1;
				// t値・p値の計算
				double t = CalcTValue(coefficients[idx], se[idx]);
				//double pOneSided = CalcOneSidedPValue(t, df);
				double pOneSided = CalcOneSidedPValue(t, df);
				double pTwoSided = Math.Min(1.0, 2.0 * pOneSided);
				// VariableStatインスタンスを追加
				stats.Add(new VariableStat
				{
					VariableName = predictorTable.Columns[i].ColumnName,
					Coefficient = coefficients[idx],
					StandardizedCoefficient = coefficients[idx] * predictorStandardDeviations[i] / responseStandardDeviation,
					Vif = regression.Vifs[i],
					PValueOneSided = pOneSided,
					PValueTwoSided = 2 * pOneSided
				});
			}

			// 標準化偏回帰係数の絶対値が大きい順に影響順を設定
			var impactOrderedStats = stats.Skip(1)
				.OrderByDescending(stat => Math.Abs(stat.StandardizedCoefficient!.Value))
				.ToList();
			for (int i = 0; i < impactOrderedStats.Count; i++)
				impactOrderedStats[i].ImpactOrder = i + 1;

			// 一括でDataTableに追加
			AddVariableStatsRows(result.VariableStats, stats, colInfo);

			// 決定係数・補正決定係数を結果に格納
			result.RSquared = r2;
			result.AdjustedRSquared = adjR2;

			// 結果を返す
			return result;
		}


		/// <summary>
		/// 変数ごとの統計情報を表すクラス
		/// </summary>
		/// <remarks>
		/// このクラスは、各変数の名前、回帰係数、VIF、片側p値、および両側p値を保持します。
		/// </remarks>
		public class VariableStat
		{
			// 変数名
			public string VariableName { get; set; } = string.Empty;
			// 回帰係数 
			public double Coefficient { get; set; }
			// 標準化偏回帰係数
			public double? StandardizedCoefficient { get; set; }
			// 影響順
			public int? ImpactOrder { get; set; }
			// VIF
			public double Vif { get; set; }
			// 片側p値
			public double PValueOneSided { get; set; }
			// 両側p値
			public double PValueTwoSided { get; set; }
		}

		/// <summary>
		/// 変数統計情報のカラム情報を表すクラス
		/// </summary>
		/// <remarks>
		/// このクラスは、変数統計情報の各カラムに対応する LinearRegressionResult.ColumnInfo インスタンスを保持します。
		/// </remarks>
		public class VariableStatColumnInfo
		{
			// 回帰係数カラム情報
			public LinearRegressionResult.ColumnInfo Coefficient { get; set; } = null!;
			// 標準化偏回帰係数カラム情報
			public LinearRegressionResult.ColumnInfo StandardizedCoefficient { get; set; } = null!;
			// 影響順カラム情報
			public LinearRegressionResult.ColumnInfo ImpactOrder { get; set; } = null!;
			// VIFカラム情報
			public LinearRegressionResult.ColumnInfo Vif { get; set; } = null!;
			// 片側p値カラム情報
			public LinearRegressionResult.ColumnInfo PValueOneSided { get; set; } = null!;
			// 両側p値カラム情報
			public LinearRegressionResult.ColumnInfo PValueTwoSided { get; set; } = null!;
		}

		/// <summary>
		/// 変数統計情報のDataTableに行を追加します。
		/// </summary>
		/// <param name="variableStats">行が追加される変数統計情報</param>
		/// <param name="stats">変数ごとの統計情報リスト</param>
		/// <param name="colInfo">変数統計情報のカラム情報</param>
		private static void AddVariableStatsRows(
			DataTable variableStats,
			IEnumerable<VariableStat> stats,
			VariableStatColumnInfo colInfo)
		{
			// 各変数統計情報をDataTableに追加
			foreach (var stat in stats)
			{
				// 新しい行を作成
				var row = variableStats.NewRow();
				// 各カラムに値を設定
				row["変数名"] = stat.VariableName;
				row["回帰係数"] = colInfo.Coefficient?.Format != null ? stat.Coefficient.ToString(colInfo.Coefficient.Format) : stat.Coefficient;
				row["標準化偏回帰係数"] = stat.StandardizedCoefficient.HasValue
					? colInfo.StandardizedCoefficient?.Format != null
						? stat.StandardizedCoefficient.Value.ToString(colInfo.StandardizedCoefficient.Format)
						: stat.StandardizedCoefficient.Value
					: DBNull.Value;
				row["影響順"] = stat.ImpactOrder.HasValue
					? colInfo.ImpactOrder?.Format != null
						? stat.ImpactOrder.Value.ToString(colInfo.ImpactOrder.Format)
						: stat.ImpactOrder.Value
					: DBNull.Value;
				row["VIF"] = colInfo.Vif?.Format != null ? stat.Vif.ToString(colInfo.Vif.Format) : stat.Vif;
				row["片側p値"] = colInfo.PValueOneSided?.Format != null ? stat.PValueOneSided.ToString(colInfo.PValueOneSided.Format) : FormatPValue(stat.PValueOneSided);
				row["両側p値"] = colInfo.PValueTwoSided?.Format != null ? stat.PValueTwoSided.ToString(colInfo.PValueTwoSided.Format) : FormatPValue(stat.PValueTwoSided);
				// 行をDataTableに追加
				variableStats.Rows.Add(row);
			}
		}
	}
}
