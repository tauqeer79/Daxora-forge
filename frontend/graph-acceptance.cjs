const assert=require('node:assert/strict');
const {buildSync}=require('esbuild');
const js=buildSync({entryPoints:['src/designers/pipelineGraph.ts'],platform:'node',bundle:true,write:false,format:'cjs'}).outputFiles[0].text;
const m={exports:{}};
new Function('module','exports','require',js)(m,m.exports,require);
const {reconnect}=m.exports;
const kinds=[{value:1,name:'Union'},{value:2,name:'Lookup'}];
const d={steps:[{id:'a'},{id:'b'}],branches:[{id:'x',steps:[{id:'u',kind:1}],afterStep:'a'},{id:'y',steps:[{id:'j',kind:2}]}]};
const link=(a,b)=>reconnect(d,kinds,a,b);
link('source','b');
assert.deepEqual(d.steps.map(s=>s.id),['b','a']);
link('lane:y','a');
assert.equal(d.branches[0].fromBranch,'y');
link('b','lane:x');
assert.equal(d.branches[0].afterStep,'b');
link('out:y','u');
assert.equal(d.branches[0].steps[0].other.branchId,'y');
assert.throws(()=>link('out:x','j'),/circular/);
delete d.branches[1].steps.find(s=>s.id==="j").other;
link('out:main','j');
assert.match(d.branches[1].steps.find(s=>s.id==="j").other.branchId,/aa01$/);
assert.throws(()=>link('u','u'),/itself/);
assert.throws(()=>link('out:x','u'),/different/);
assert.throws(()=>link('out:x','a'),/lookup/);
const {downstream,pipelineGraph}=m.exports;
const graph=pipelineGraph({source:{objectPath:'events'},target:{table:'main'},steps:[{id:'one'},{id:'two'}],
  branches:[{id:'fork',afterStep:'one',steps:[],target:{table:'side'}},
    {id:'merge',steps:[{id:'join',other:{branchId:'fork'}}],target:{table:'joined'}}]},kinds);
const reach=id=>downstream(graph,id).map(c=>c.id).sort();
assert.deepEqual(reach('out:fork'),['join','out:merge']);
assert.deepEqual(reach('two'),['out:main']);
assert.deepEqual(reach('one'),['join','lane:fork','out:fork','out:main','out:merge','two']);
assert.deepEqual(reach('out:merge'),[]);
console.log('13 graph assertions passed');

