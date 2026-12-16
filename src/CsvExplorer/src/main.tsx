import { render } from 'preact';
import './ui/styleUnits';
import './styles/app.css';
import { App } from './ui/App';

render(<App />, document.getElementById('app')!);
