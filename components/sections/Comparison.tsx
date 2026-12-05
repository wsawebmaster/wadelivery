import { GradientText } from '@/components/ui/GradientText'
import { comparisonRows } from '@/lib/landing'
import { Reveal } from './Reveal'

export function Comparison() {
  return (
    <section className="section" id="comparativo" aria-labelledby="compareTitle">
      <div className="container">
        <Reveal className="section-head">
          <span className="eyebrow">Comparativo</span>
          <h2 id="compareTitle">WaDelivery vs. <GradientText>plataformas tradicionais</GradientText></h2>
          <p>Menos comissão, mais controle da operação.</p>
        </Reveal>

        <Reveal className="compare">
          <table className="compare-table">
            <thead>
              <tr>
                <td className="compare-void" />
                <th scope="col" className="compare-us">WaDelivery</th>
                <th scope="col" className="compare-them">Plataformas tradicionais</th>
              </tr>
            </thead>
            <tbody>
              {comparisonRows.map((row) => (
                <tr key={row.label}>
                  <th scope="row">{row.label}</th>
                  <td><span className="ok">{row.us}</span></td>
                  <td><span className="bad">{row.them}</span></td>
                </tr>
              ))}
            </tbody>
          </table>
        </Reveal>
      </div>
    </section>
  )
}
