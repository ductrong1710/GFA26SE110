import { haversineDistanceMeters } from './geo.js'

export function matchBoundaryPoints(measured, survey) {
  if (!measured.length || !survey.length) return []

  // The rectangular Hungarian algorithm assigns every row to a unique column.
  const reversed = measured.length > survey.length
  const [rows, columns] = reversed ? [survey, measured] : [measured, survey]
  const costs = rows.map(row => columns.map(column => haversineDistanceMeters(row, column)))
  const rowPotential = new Float64Array(rows.length + 1)
  const columnPotential = new Float64Array(columns.length + 1)
  const rowByColumn = new Int32Array(columns.length + 1)
  const previousColumn = new Int32Array(columns.length + 1)

  for (let row = 1; row <= rows.length; row++) {
    rowByColumn[0] = row
    const visited = new Uint8Array(columns.length + 1)
    const minCost = new Float64Array(columns.length + 1).fill(Infinity)
    let column = 0
    do {
      visited[column] = 1
      const assignedRow = rowByColumn[column]
      let delta = Infinity
      let nextColumn = 0
      for (let candidate = 1; candidate <= columns.length; candidate++) {
        if (visited[candidate]) continue
        const cost = costs[assignedRow - 1][candidate - 1] - rowPotential[assignedRow] - columnPotential[candidate]
        if (cost < minCost[candidate]) {
          minCost[candidate] = cost
          previousColumn[candidate] = column
        }
        if (minCost[candidate] < delta) {
          delta = minCost[candidate]
          nextColumn = candidate
        }
      }
      for (let candidate = 0; candidate <= columns.length; candidate++) {
        if (visited[candidate]) {
          rowPotential[rowByColumn[candidate]] += delta
          columnPotential[candidate] -= delta
        } else {
          minCost[candidate] -= delta
        }
      }
      column = nextColumn
    } while (rowByColumn[column])

    do {
      const previous = previousColumn[column]
      rowByColumn[column] = rowByColumn[previous]
      column = previous
    } while (column)
  }

  return Array.from(rowByColumn.subarray(1)).flatMap((row, column) => {
    if (!row) return []
    const [measuredIndex, surveyIndex] = reversed ? [column, row - 1] : [row - 1, column]
    return [{ measuredIndex, surveyIndex }]
  })
}
